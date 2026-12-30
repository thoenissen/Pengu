# Twitch application

Pengu needs the client ID and the client secret of a Twitch application to receive the events of the observed channels. No streamer has to authorize the application, and Twitch needs no access to Pengu.

Create one application per installation. Twitch does not allow sharing a client ID, and an application has at most five conduits, of which every installation uses one.

## Create the application

1. Sign in to the [Twitch developer console](https://dev.twitch.tv/console) with any Twitch account. The account needs two-factor authentication.
2. Open *Applications* and select *Register Your Application*.
3. Fill in the form:
   - **Name**: any name that is not taken yet.
   - **OAuth Redirect URLs**: `http://localhost`. The form requires an address, but Pengu does not use it.
   - **Category**: for example *Chat Bot*.
   - **Client Type**: *Confidential*. Only this type has a client secret.
4. Create the application and select *Manage*.
5. Copy the **Client ID**, select *New Secret* and copy the **Client Secret**. Twitch shows the secret only once; a new one makes the previous one invalid.

## Enter the credentials

Enter both values on the *Settings* page of the web interface. Pengu checks them on every save and stores them in any case. The page shows one of these results:

| Result | Meaning |
|---|---|
| Twitch accepted the credentials. | The connection follows within seconds |
| Twitch rejected the credentials. | The client ID or the client secret is wrong, or the secret was replaced |
| The credentials could not be checked | Twitch did not answer. The credentials are stored, and Pengu keeps trying to connect |

The secret is stored encrypted and never shown again. When it cannot be decrypted anymore, for example because the database was restored only partially, it counts as not set and has to be entered again.

## Manage the notifications

Select *Add channel* on the *Twitch* page. A notification consists of:

- **Twitch channel**: the name as it appears in the address of the channel, or the address itself, for example `https://www.twitch.tv/name`. It cannot be changed afterwards; add another notification instead. When the streamer renames the channel at Twitch, Pengu takes over the new name automatically within about an hour. Every channel can be added once.
- **Discord channel**: a text or announcement channel of the server.
- **Mention**: nobody, `@everyone` or one role.
- **Text**: at most 500 characters. These placeholders are replaced:

| Placeholder | Value |
|---|---|
| `{streamer}` | Display name of the channel |
| `{title}` | Title of the stream |
| `{game}` | Name of the game |
| `{url}` | Address of the channel |

*Pause* stops observing a channel until *Resume*. *Delete* asks for confirmation and removes the notification from the page at once. The message of a running stream then shows that the stream has ended, see [Announcements](#announcements).

### Missing permissions

The page warns when the bot lacks a permission in the selected Discord channel. It names the first missing one of:

1. *View Channel*
2. *Send Messages*
3. *Mention Everyone*, which is only needed for `@everyone` and for a role that not everybody can mention

The notification is saved in any case. Grant the permission to the bot or its role in the permissions of the Discord channel or in the server settings, see [discord.md](discord.md#invite-the-bot).

Without *Mention Everyone*, Discord accepts the message, but it notifies nobody.

### Announcements

When a stream starts, Pengu sends one message with the mention, the text, the title, the game with its box art, a preview image, the start and a button that leads to the channel. What Twitch does not provide is left out. This often applies to the preview image, which does not exist in the first minutes of a stream.

Usually the message follows within seconds. These are the exceptions:

- While Discord is not reachable, Pengu tries again until the message is sent or the stream has ended. For the streams of the next point it stops 15 minutes after their start.
- A stream that started while Pengu was not running or before its channel was added or resumed is only announced when it started less than 15 minutes ago.
- A stream that restarts within ten minutes of its end does not get another message.
- When Discord rejects the message, for example because of a missing permission, a deleted Discord channel or because the bot was removed from the server, it is not sent later. This also applies when the cause is corrected or the bot is invited again while the stream is live. The next stream is announced again.
- When Discord does not confirm the message, it may exist already, so it is not sent again.

During the stream, Pengu edits the message without notifying anybody again:

- A new title or game appears within seconds.
- The preview image is refreshed every ten minutes. While Twitch has none, the last one stays.
- A changed text or mention of the notification or a new name of the Twitch channel appears with the next of these updates. The message stays in its Discord channel when another one is selected.
- While the notification is paused, the message of a live stream does not change until the notification is resumed or deleted.

After the end, the message stays, without the preview image. It shows how long the stream lasted, or only that it has ended when Pengu missed the end. When the stream restarts within ten minutes, the same message is live again. A message that is deleted in Discord does not come back.

When a notification is deleted during a stream, its message shows that the stream has ended, without a duration, although the stream may still be running. While Discord is not reachable, Pengu tries again until the message is changed. When Discord rejects the change, for example because of a missing permission, the message stays as it is, and only the log contains the reason.

When the channel is added again within two days, a stream that was announced before is not announced again. While it is still live, its message is live again with the new text and mention, but notifies nobody and stays in its previous Discord channel. An announcement that Discord rejected is not repeated either. One that was still waiting for Discord is only sent within 15 minutes of the start.

### Test message and last error

*Send test message* sends a message with the current title and game of the channel. It is marked as a test, mentions nobody and can also be sent for a paused notification.

When a message could not be sent or Discord rejected a change of it, the page shows the *last error* at its notification. After correcting the cause, send a test message: it confirms the correction and clears the error. Otherwise the error stays until the next announcement succeeds; neither editing the notification nor a later change of a message clears it.

A rejected change is not repeated by itself. The next change or refresh brings the message up to date, but a message whose closing was rejected stays as it is.

After another Discord channel was selected, the error can return: the message of a running stream is still updated in the previous channel until the stream ends.

## State of the connection

The *Overview* page lists the channels that are live and shows the state:

| State | Meaning |
|---|---|
| Not configured | The client ID or the client secret is missing |
| Credentials rejected | Twitch does not accept the credentials. Pengu tries again every two minutes and immediately after saving |
| Connecting | The connection is being established |
| Connected | Events are received |
| Disconnected | The connection failed or was lost. Pengu tries again with increasing delays of at most two minutes; the log contains the reason |

Streams that start or end during an interruption are recorded afterwards. Twitch does not tell when a stream ended meanwhile, so such an end has no time.
