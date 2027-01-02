# Pengu – Project Concept

This document is the single source of truth for the scope, architecture and domain rules of Pengu. GitHub issues reference the sections below. It describes the target state; [architecture.md](architecture.md) describes the current code.

## Table of Contents

1. [Vision](#1-vision)
2. [Fixed Constraints](#2-fixed-constraints)
3. [Architecture](#3-architecture)
4. [Configuration](#4-configuration)
5. [Access](#5-access)
6. [Twitch Notifications](#6-twitch-notifications)
7. [Web Interface](#7-web-interface)
8. [Data Model](#8-data-model)
9. [Repository, CI/CD and Development Workflow](#9-repository-cicd-and-development-workflow)

---

## 1. Vision

Pengu is a self-hosted Discord bot that covers several purposes for **one Discord server**. Everything is configured in its web interface.

The first feature announces Twitch channels that go live.

## 2. Fixed Constraints

| Area | Decision |
|---|---|
| Runtime | .NET 11 |
| Bot | Discord.Net, slash commands, messages with Components V2 |
| Web interface | Blazor Web App |
| Structure | One application for the bot and the web interface |
| Database | PostgreSQL with Entity Framework Core |
| Discord servers | Exactly one per installation |
| Hosting | Docker; publicly reachable, TLS is terminated by a reverse proxy |
| Code style | `Reihitsu.Analyzer` (warnings as errors) and `reihitsu-format` (`Reihitsu.Cli`) |
| Language | **English only**: code, documentation, issues, web interface, commands and notifications. No localization. |
| License | MIT |

## 3. Architecture

One ASP.NET Core process hosts the bot and the Twitch connection as background services, and the web interface. This keeps deployment to a single container and lets all parts use the same services without an API between them. Consequently there is exactly one instance.

Blazor uses server rendering with optional server interactivity, because the web interface works directly with the services of the process.

Database migrations run automatically on startup. The Data Protection keys are stored in the database, so sign-ins and encrypted settings survive a new container.

The bot only serves the configured server: slash commands are registered for that server, and events and interactions of other servers are ignored.

## 4. Configuration

### 4.1 Environment variables

Only what the application needs before an administrator can sign in comes from environment variables. All of them are required; the application stops on startup with a message that names every missing one.

| Variable | Purpose |
|---|---|
| `ConnectionStrings__Database` | PostgreSQL connection string |
| `Discord__Token` | Token of the bot |
| `Discord__ServerId` | ID of the Discord server |
| `Discord__ClientSecret` | OAuth2 client secret for the sign-in; the client ID is read from Discord with the bot token |

### 4.2 Settings in the database

Every other setting is stored in the database, edited in the web interface and applied without a restart:

| Setting | Purpose |
|---|---|
| Twitch client ID and client secret | Credentials of the Twitch application |

Secrets are encrypted with ASP.NET Core Data Protection. They are never logged or shown; the web interface only shows whether one is set.

## 5. Access

- Users sign in with Discord (OAuth2, scope `identify`).
- Access requires the **Administrator** permission on the configured server. The owner of the server has it implicitly. *Manage Server* is not enough.
- The bot determines the permission from the roles of the member, not from data of the browser. It is checked again during a session, so a user who loses the permission loses access within five minutes, including open interactive pages. When Discord cannot be asked, the last result counts for a few minutes; afterwards access is denied.
- An anonymous visitor only sees the start screen of the sign-in with the logo. Every address that requires an administrator leads there.
- A sign-in ends after 14 days without use and survives closing the browser.
- Everything requires an administrator except the sign-in and sign-out, the access denied and error pages (including the not found page), static files and `GET /health`.

## 6. Twitch Notifications

### 6.1 Notification

An administrator adds Twitch channels. For each channel they choose the Discord channel, the mention (none, one role or `@everyone`) and the text of the announcement with the placeholders `{streamer}`, `{title}`, `{game}` and `{url}`. A notification can be paused. A Twitch channel is configured at most once.

- A channel is added by its name or its address, which the application looks up at Twitch.
- The default text is `{streamer} is now live on Twitch!`. A text is required, has at most 500 characters and is rejected when it contains an unknown placeholder.
- The bot needs the permissions *View Channel* and *Send Messages* in the Discord channel, and *Mention Everyone* when the mention is `@everyone` or a role that is not mentionable. A missing permission is shown but does not prevent saving.
- Deleting a notification asks for confirmation and closes the message of a live stream, see [6.4](#64-life-cycle). The notification disappears at once. It is removed with its recorded streams after two days, or later while a message still has to be closed.

### 6.2 Detecting changes

Twitch pushes changes through **EventSub**. The application receives them over an outgoing WebSocket connection that is assigned to a **conduit**, and does not poll for them. A conduit belongs to the Twitch application and holds the subscriptions independently of the connection. This needs neither a public endpoint nor a Twitch user sign-in; subscriptions made directly on a WebSocket would need a user token and are limited to a total cost of 10, which three subscriptions per channel exceed with the fourth channel.

- For every active notification it subscribes to `stream.online`, `stream.offline` and `channel.update` with an app access token. None of them requires the streamer to authorize the application.
- Subscriptions are created and deleted together with the notifications.
- The application uses one conduit with one shard. It stores the ID of the conduit, reuses it and creates it again when Twitch has deleted it, which happens after 72 hours without a connection.
- After the welcome message, the application assigns the session to the shard within ten seconds. When the keepalive messages stop or the connection is lost, it connects again with increasing delays and assigns the new session; the subscriptions stay with the conduit.
- On a reconnect message, it connects to the given address and closes the old connection only after the welcome message of the new one.
- It stores the event and processes it separately from receiving, and ignores message IDs it has already processed.
- Only streams of the type `live` count. Reruns, premieres and watch parties are neither recorded nor announced, because the Twitch API does not list them as live.
- `stream.online` contains neither title nor game. They are read from the Twitch API when the event is processed.
- On startup, after every new session, after a change of the Twitch settings, after a notification was added, paused, resumed or deleted, and once per hour, the application reconciles: it restores missing or revoked subscriptions, removes orphaned ones of its own conduit and compares the live state once. This recovers events missed during a downtime or an interruption, because Twitch does not send them again. This is a safety net, not the detection.
- The reconciliation also reads the login, the display name and the profile image of every channel by its user ID, also for paused notifications, and stores changed ones. After a rename at Twitch, the new name is therefore used after an hour at the latest, as long as Twitch answers. A channel that Twitch no longer returns keeps its stored values, and a failure to read them does not prevent the other steps.
- Twitch does not tell the time of an end that was missed, so the reconciliation records it as unknown.
- When a session, a subscription or a stream was new, and after a notification was added, paused, resumed or deleted, the reconciliation is repeated after five minutes, because the Twitch API can still answer with an earlier state.
- The reconciliation also runs five minutes after every stream start that comes from an event, because the Twitch API can still answer with the previous title and game at the start.

### 6.3 Message

The message uses Components V2:

```
@everyone Arcanum_LP is now live on Twitch!
┃ <name of the streamer>                [profile image of the streamer]
┃ Live since <timestamp>
┃ twitch.tv/<login of the streamer>
┃ ─────────────────────────────────
┃ <title of the stream>                 [box art of the game]
┃ Playing: <game>
┃ [ preview image of the stream ]
┃ [ Watch on Twitch ]
┃ Pengu • Twitch • <time of the last change>
```

- The frame is purple while the stream is live and grey after its end.
- The last line is small and tells when the message was sent or changed last, which includes every refresh of the preview image.
- Times are Discord timestamps, which every client shows in its own time zone.
- Only the configured mention may notify somebody. Titles and names never trigger a mention.
- Titles and names are shown as plain text; characters that format a text in Discord have no effect in them.
- A game, profile image, box art or preview image that is missing is left out. Without title and game, the separator and the box art are left out as well. Twitch usually has no preview image in the first minutes of a stream.
- The preview image gets a changing query parameter, because Discord caches images by address.
- After the end, `Stream ended after 3 h 25 min` replaces the line `Live since <timestamp>`, or only `Stream ended` when the end was missed or the notification was deleted during the stream. The preview image is removed, everything else stays. The duration counts from the first start, including interruptions of at most ten minutes.

### 6.4 Life cycle

| Event | Reaction |
|---|---|
| Stream starts | One message with the configured mention |
| Title or game changes | The message is edited; no new mention |
| Stream is running | The preview image is refreshed every ten minutes; this needs no request to the Twitch API |
| Stream ends | The message stays and shows that the stream has ended and how long it lasted; when the end was missed, it shows no duration |
| Notification is deleted | The message shows that the stream has ended, without a duration when no end was recorded |
| Stream restarts within ten minutes of its end | The same message continues; no new mention. When the end is unknown, the ten minutes count from the last time the stream was known to be live |

- A stream is announced at most once, also across restarts of the application.
- A start that came from an event is announced as long as the stream is live, also when the announcement is delayed, for example by an outage of Discord or Twitch or by a restart. This includes a start whose event could not be processed and that the reconciliation recorded instead; the application knows such an event for one day. More than 15 minutes after the start, Twitch is asked first whether the stream is still live.
- A stream that is discovered by the reconciliation or by adding a channel is only announced when it started less than 15 minutes ago. This also applies to repeated attempts and to a restart that the reconciliation discovers.
- An event that is processed while the notification is paused has no effect. When its stream is still live after resuming, the rule for discovered streams applies.
- When it is unknown whether Discord created the message, it is not sent again, and the error is shown at the notification.
- Only a failure that passes by itself, such as a missing connection to Discord or a rate limit, is repeated. When Discord rejects the announcement, for example because of a missing permission or a missing Discord channel, or when the bot is not a member of the server anymore, it is not sent again, also not after the cause was corrected. The next announcement is that of the next stream; a restart within ten minutes belongs to the same stream.
- When a message was deleted in Discord, it is neither edited nor sent again.
- When Discord rejects a change of the message, the error is shown at the notification and the change is not repeated by itself; the next change or refresh brings the message up to date. A rejected closing is not repeated. A failure that passes by itself and an unknown outcome are repeated, because an edit cannot create a second message.
- The error stays when a later change of a message succeeds; only the next announcement or a test message clears it.
- A changed text or mention and a changed name or profile image of the Twitch channel apply to the running message with its next edit and notify nobody.
- While a notification is paused, the message of a live stream stays unchanged until it is resumed or deleted. An end that was recorded before is still shown.
- A failure to change the message never prevents the deletion of a notification. A failure that passes by itself is repeated until the message is closed. A rejected closing is not repeated and only logged, so the message stays as it is.
- A channel that is added again within two days keeps its recorded streams. A stream is therefore not announced a second time, and the message of a stream that is still live continues in its Discord channel with the new text and mention, without notifying anybody. An announcement that was not sent yet follows the rule for discovered streams.
- A message stays in its Discord channel when the notification gets another one.
- While the stream is live, a message keeps its last preview image when there is no new one.
- When a message cannot be sent, for example because of missing permissions, the web interface shows the error at the notification.

### 6.5 Test message

The web interface can send a test message for every notification. It is marked as a test and mentions nobody. It can also be sent while the notification is paused.

It contains the configured text without the mention, the current title and game of the channel, which Twitch also tells while the channel is offline, the images that exist, and the current time as the start. When Twitch does not answer, it shows a placeholder as the title and no game. It does not record a stream. An error is shown at the notification like the one of an announcement, and success clears it.

## 7. Web Interface

| Page | Content |
|---|---|
| Start screen | Logo; public |
| Overview | State of the bot and of the Twitch connection, channels that are live |
| Twitch | Notifications: add, edit, pause, delete, send a test message; last error |
| Settings | Settings of [4.2](#42-settings-in-the-database) with a check of the Twitch credentials: they are checked on every save and stored in any case, and the page shows whether Twitch accepts them |

The navigation bar of every page holds the button to sign in, or the user name and the button to sign out.

Discord channels and roles are chosen from lists that the bot provides, never by typing an ID. The layout works on phones.

## 8. Data Model

| Entity | Content |
|---|---|
| Setting | Key and value; secrets encrypted; also holds the ID of the Twitch conduit, which is not editable |
| Twitch notification | Twitch user ID, login, display name and address of the profile image, Discord channel, mention, text, paused, last error, time of the deletion (empty while it exists) |
| Stream | Notification, Twitch stream ID, title, game, start, start after the last restart, whether it is live, last time it was known to be live, end (empty while it is live, when it was missed and when the notification was deleted during the stream), state of the announcement and its deadline (empty when the start came from an event), Discord channel and message ID, what the message shows (title, game, images, whether it is live, end) and when it was updated last |
| Twitch event | Message ID, type, content, received and processed time, notification for which it was given up (empty for every other event and after the channel was deleted and added again); deleted after one day |

Twitch channels are identified by their user ID, because the login name can change. Times are stored in UTC.

## 9. Repository, CI/CD and Development Workflow

- Issues are implemented by the squad ([`squad/README.md`](../squad/README.md)) in agent sessions: branch, pull request, green CI, merge to `main`.
- `ci.yml` checks the formatting, builds with warnings as errors and runs the unit, integration and script tests.
- `release.yml` runs CI on `main` and on tags `v*`, then publishes the image to `ghcr.io/<owner>/pengu`: `latest` and `sha-<short>` from `main`, the semantic version from tags.
- `codeql.yml` analyzes the code on pull requests, on `main` and weekly.
- Dependabot updates NuGet packages, GitHub Actions and Docker images weekly. GitHub Actions are pinned to commit SHAs, base images to digests.
- Integration tests need Docker and carry the trait `Category=Integration`.
