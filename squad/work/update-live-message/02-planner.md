Role: planner
Commit: 97d84e9
Verdict: plan ready

## Goal

The message of a stream follows the stream. While it is live, a changed title or game and a new preview image every ten minutes appear in the same message, without notifying anybody again. When the stream ends, the message stays, says so and tells the duration, unless the end was missed. A restart within ten minutes makes the same message live again. This also holds across a downtime, and a message that somebody deleted in Discord does not come back.

## Acceptance criteria

| Criterion | Met by | Test |
|---|---|---|
| A change of title or game edits the message without a new mention | `TwitchMessageUpdater` compares the record with what the message shows and edits it (`PATCH`, never `POST`). Discord does not notify for an edit; the allowed mentions are still passed explicitly | `TwitchMessageUpdaterTests.ChangeEditsMessage` |
| The preview image is refreshed while the stream is live, without a request to the Twitch API | Refresh ten minutes after the last update; the box art address is stored, the preview is only checked at the image server | `PreviewIsRefreshedWithoutTwitchApi`, `RefreshWakesTheLoop`, `MissingPreviewKeepsMessage` |
| After the end, the message stays and shows the end and the duration; no duration when the end was missed | New end line in `TwitchMessageBuilder`; the updater closes the message | `TwitchMessageBuilderTests.EndReplacesStart` (texts), `TwitchMessageUpdaterTests.EndClosesMessage`, `MissedEndShowsNoDuration` |
| A restart within ten minutes continues the message without a new mention; a later one creates a new message | The recorder already continues or adds the record; the updater makes the continued message live again | `RestartContinuesMessage`; the existing `TwitchAnnouncerTests.RestartedStreamIsNotAnnouncedAgain` covers that no second message is sent and that a later one gets a new message |
| A message that was deleted in Discord is not sent again | New state `Deleted`, set when an edit answers that the message does not exist | `DeletedMessageIsNotSentAgain` |
| A stream that ended during a downtime is closed after the next start | The startup reconciliation ends the record, the updater runs after it in the same pass | `EndDuringDowntimeClosesMessage`, `EndDuringOutageOfDiscordClosesMessage` |

## Approach

### Overview

Every pass of the loop in `TwitchEventService` gets a last step after announcing: a new scoped service `TwitchMessageUpdater` edits the messages that are not up to date.

**Decision: compare instead of signalling.** The record stores what its message shows; a message is out of date when that differs from the record. The recorder and the reconciler change title, game, live state and end in six places (`ChangeAsync`, `EndAsync`, `ContinueOrAddRecord`, `EndPreviousAsync`, `CompareOfflineAsync`, `CompareRecordedAsync`). Comparing needs no change in any of them, survives a restart, and covers events and reconciliation alike. A flag would have to be set in each place.

An edit always contains the whole message and can be repeated without harm, so no claim like `Sending` is needed.

### `Infrastructure/Bot`

- `ServerMessageSender.EditAsync(ulong channelId, ulong messageId, MessageComponent components, AllowedMentions allowedMentions, TimeSpan timeout) : Task<ServerMessageResult>`
  - Uses `FindChannel`, then `channel.ModifyMessageAsync(messageId, ...)` with `DiscordRequestOptions.CreateWithoutWaiting`, and sets `Components`, `AllowedMentions` and `Flags = MessageFlags.ComponentsV2`.
  - Checked with Discord.Net 3.20.2 against `DiscordRestClientStub`: this sends one `PATCH channels/{id}/messages/{id}` and does not read the message first. Without the explicit flag, the flag is missing in the request.
- New `ServerMessageStatus.Missing`: the message, or the channel that contained it, does not exist anymore. Only `EditAsync` returns it, for `DiscordErrorCode.UnknownMessage` (10008), `UnknownChannel` (10003), and a channel that `FindChannel` does not find on a connected server. `SendAsync` keeps `Rejected` for a missing channel.
- Everything else keeps the classification of `Classify`. Adapt the doc comments of `ServerMessageStatus` and `ServerMessageResult`, which only speak of creating.

### `Features/Twitch`

- `TwitchStream` gets the shown content, see *Data and configuration*. `TwitchAnnouncementState` gets `Deleted = 4`: the message was deleted in Discord; it is neither edited nor sent again.
- `TwitchAnnouncer.StoreResultAsync` stores the shown content together with `Sent` (title, game, box art, live, time of the update).
- `TwitchMessageContent` gets `IsEnded` and `Duration` (`TimeSpan?`). `TwitchMessageBuilder.Build` replaces the line `Live since ...` with the end line when `IsEnded` is set. Texts:
  - `Stream ended after 3 h 25 min`; `3 h` without minutes; `25 min` below one hour; hours are not split into days; minutes are rounded down
  - `Stream ended after less than a minute` below one minute, also for a negative value
  - `Stream ended` without a duration
- `TwitchOptions.PreviewInterval`, ten minutes.
- `TwitchMessageUpdater` (scoped, registered in `TwitchServiceCollectionExtensions`), with two public methods:
  - `Task<bool> UpdateAsync(CancellationToken)` edits everything that is due and returns whether something has to be repeated soon.
  - `Task<TimeSpan?> GetTimeUntilRefreshAsync(CancellationToken)` returns the time until the next refresh, `null` when no message is live.

**Which records are due** (one query, ordered by `LiveSince`): `Announcement == Sent`, and the stream has ended or the notification is not paused, and one of:

- `IsLive`, `EndedAt`, `Title` or `Game` differs from the shown value
- the stream is live and `MessageUpdatedAt` is `PreviewInterval` or longer ago

**One edit:**

1. `CheckChannel` for the stored `DiscordChannelId` of the record, not the channel of the notification, before any request to Twitch. Only `NotAvailable` ends the attempt here and returns `true`. Every other failure is left to `EditAsync`, because `CheckChannel` keeps reporting a missing channel as `Rejected`, while `EditAsync` tells it as `Missing`.
2. Box art: look it up only when `Game` differs from `MessageGame`; otherwise use the stored address. This keeps the refresh and usually the end free of the Twitch API.
3. Preview: `FindPreviewAsync` while the stream is live; none after the end. When only the refresh is due and there is no preview, skip the request to Discord, so a short failure does not remove the image, and only store the time. When title, game or live state differ as well, the edit is sent without the image, and the next refresh adds it again.
4. Build with the current text and mention of the notification, `StartedAt` of the record and `Duration = EndedAt - StartedAt`.
5. `EditAsync` with `CreateAllowedMentions` of the notification and `MessageTimeout`.

**Outcome:**

| Status | Reaction |
|---|---|
| `Sent` | Store the shown content and the time |
| `Missing` | State `Deleted`; no error, because deleting a message is intended |
| `Rejected` | Store the content and the time as if it had succeeded, so it is not repeated by itself; store the error at the notification; log a warning. The next change or refresh sends the whole message again; a rejected closing is final |
| `NotAvailable`, `Unknown` | Store nothing, return `true`; an edit whose outcome is unknown can simply be repeated |

An exception for one record is logged, does not prevent the others, and returns `true`. It must never lead to `false`: the record stays due, and the loop would then run without a pause.

**Decision: allowed mentions of an edit.** Discord rebuilds the mentions of a message from the `allowed_mentions` of the edit; without the field, it uses the defaults ("Edit Message" in the Discord API documentation). So the field is required. The current mention of the notification, which the text also shows, is passed rather than nobody, so the message remains a mention of the role or `@everyone` for those who have not read it yet.

**Decision: errors.** A successful edit does not clear `LastError`. Otherwise the refresh of a running message would hide, within ten minutes, the error of a test message for a corrected Discord channel. The next announcement or test message clears it, as `docs/twitch.md` already describes. Temporary failures of an edit are only logged, because nothing would clear them.

### `TwitchEventService`

- `ExecuteAsync`: events, reconciliation, announcing, updating. Updating comes last, so a start is announced before other messages are maintained.
- New `UpdateMessagesAsync` with a failure counter and `_nextUpdate`, built like `AnnounceAsync`. After a failure, `_nextUpdate` follows only `TwitchFailures.GetDelay`; otherwise it follows `GetTimeUntilRefreshAsync`. Combining both would busy-loop, because a failed record stays due. `_nextUpdate` takes part in the calculation of `next`.
- Accepted: like an announcement, an edit occupies the loop for at most `MessageTimeout`. Events are received and stored independently of it.

## Discord surface

No new commands, events, gateway intents or bot permissions. The bot edits only its own messages and does not read them, so *Read Message History* is not needed.

## Data and configuration

Migration `AddTwitchMessageContent`, new columns of `TwitchStreams`:

| Property | Type | Content |
|---|---|---|
| `MessageTitle` | `string?` | Title that the message shows |
| `MessageGame` | `string?` | Game that the message shows |
| `MessageBoxArtAddress` | `string?` | Box art of `MessageGame`, or `null` when there is none |
| `IsMessageLive` | `bool` | Whether the message shows the stream as live |
| `MessageEndedAt` | `DateTimeOffset?` | End from which the shown duration was calculated |
| `MessageUpdatedAt` | `DateTimeOffset?` | Last time the message was sent, edited or checked for a new preview |

`DiscordChannelId` and `DiscordMessageId` stay as they are.

Messages sent before the migration have no shown title, so each is edited once after the update: a live one is refreshed, an ended one, which shows "live" until today, is closed. This needs no data migration.

No new settings. `PreviewInterval` is a constant of `TwitchOptions`, which is not bound to the configuration.

## Concept and documentation

- `docs/concept.md`
  - 6.3: the end line in both forms, that an ended message has no preview image and keeps everything else, and that the duration counts from the first start, including interruptions of at most ten minutes.
  - 6.4:
    - When Discord rejects a change of the message, the error is shown at the notification and the change is not repeated by itself; the next change or refresh brings the message up to date. A rejected closing is not repeated. A failure that passes by itself is repeated.
    - A changed text or mention applies to the running message with its next edit and notifies nobody.
    - A paused notification leaves the message of a live stream unchanged until it is resumed, and an end that was recorded before is still shown.
    - A message stays in its Discord channel when the notification gets another one.
    - A refresh without a preview keeps the previous image.
  - 8: the entity *Stream* also holds what its message shows and when it was updated last.
- `docs/architecture.md`, *Twitch*: a point *Updating* (comparison, order in the loop, reaction per outcome, stored box art, why success does not clear the error); add the step to *Processing*; add `Deleted` to the states in *Announcing*.
- `docs/twitch.md`: how the message changes during and after the stream in *Announcements*; rejected changes in *Test message and last error*.
- `docs/discord.md`: name the updates of the messages in the row of the Twitch notifications; the permissions stay the same.

## Tests

All in `tests/Pengu.Tests`. Tests with a database carry `Category=Integration`; Docker is not available in this sandbox, so they run in CI.

**Test support**

- `DiscordRestClientStub`: answer `PATCH channels/{id}/messages/{id}` with the message; expose `Edits`; let edits fail independently of new messages (status and code, exception, rate limit); mark a message as deleted, which answers 404 with code 10008. This comes first: at the moment such a request gets 404 with code 10004, which would store an error in existing announcer tests.
- `TwitchApplication`: `Edits` across restarts, next to `Messages`.
- Move `EndStreamAsync` from `TwitchAnnouncerTests` to `TwitchApplication`, because both classes need it.

**`Infrastructure/Bot/ServerMessageSenderTests`** (no database)

- `MessageIsEdited`: one `PATCH` to channel and message with the Components V2 flag, the components and explicit `allowed_mentions`; no `GET` of the message.
- `FailedEditIsClassified`: 10008 and 10003 lead to `Missing`; 50001 and 400 to `Rejected`; 500 to `Unknown`; a connection failure and a rate limit to `NotAvailable`.
- `EditInMissingChannelIsMissing`: no request, while `SendAsync` still returns `Rejected`.

**`Features/Twitch/TwitchMessageBuilderTests`** (no database)

- `EndReplacesStart`: theory over no duration, negative, 59 seconds, 1 minute, 59 minutes, 60 minutes, 3 h 25 min, 26 h 5 min; no `Live since`; the button remains.

**`Features/Twitch/TwitchMessageUpdaterTests`** (new, integration)

- `ChangeEditsMessage`: `channel.update` with a new title, then a new game: one `PATCH` each to the stored message, new texts, one `POST` in total, explicit `allowed_mentions`. The game change looks the box art up, the title change does not. A further pass without a change sends nothing.
- `PreviewIsRefreshedWithoutTwitchApi`: nothing after nine minutes; after ten, one `PATCH` with another preview address and the same box art, while the requests in `Twitch.Requests` other than `PreviewRequest` do not increase. Nothing after the end.
- `RefreshWakesTheLoop`: with a short `PreviewInterval`, moving the clock leads to a `PATCH` without `SynchronizeAsync`.
- `MissingPreviewKeepsMessage`: without a preview, a refresh sends no `PATCH`; the next one with a preview does.
- `EndClosesMessage`: end after 3 h 25 min: one `PATCH` with the duration, no preview, no `POST`.
- `MissedEndShowsNoDuration`: the reconciliation finds the end; `Stream ended` only. When the event of this end arrives later, the duration follows.
- `RestartContinuesMessage`: end, restart after five minutes: the same message shows `Live since` with the first start; after the next end, the duration counts from the first start. One `POST` in total.
- `DeletedMessageIsNotSentAgain`: deleted message, then a change: one `PATCH`, state `Deleted`, no error. A further change, the refresh, the end, a restart within ten minutes and a restart of the application cause neither `PATCH` nor `POST`; the next stream is announced.
- `DeletedDiscordChannelCountsAsDeletedMessage`: no request, no error.
- `EndDuringDowntimeClosesMessage`: stop, end at Twitch, more than five minutes later start: closed without a duration, no `POST`.
- `EndDuringOutageOfDiscordClosesMessage`: edits fail with a connection failure during the end, then across a restart; closed with the duration once Discord answers; `LastError` stays empty.
- `UnknownOutcomeIsRepeated`: 500 for an edit, then success.
- `RejectedEditIsShown`: 403 for a change: error at the notification, no repetition before the next change or refresh, which succeeds and keeps the error; a test message clears it.
- `RejectedClosingIsFinal`: 403 for the end: error at the notification, no further `PATCH` after ten minutes and after a restart of the application, also when Discord accepts edits again.
- `FailureDoesNotAffectOtherMessages`: a failing edit in one channel does not prevent the one in the other.
- `PausedNotificationKeepsMessage`: no edit while paused, also after ten minutes; after resuming, a stream that ended meanwhile is closed. An end recorded before the pause is still shown.
- `ChangedNotificationAppliesToMessage`: a new text, another mention and another Discord channel: saving alone sends nothing; the next edit is one `PATCH` with the new text and mention to the original channel and message, without a `POST`.
- `MessageFromBeforeTheUpdateIsClosed`: an ended record in the state `Sent` without shown content gets exactly one edit.

`MigrationTests.ModelMatchesMigrations` covers the migration.

## Out of scope

- Closing the message when its notification is deleted (#17). Until then it stays "live", because the record is deleted with the notification.
- New names after a rename at Twitch (#18). An edit uses the stored names.
- Keeping the preview address up to date for test messages; they are not recorded.

## Open questions

_None._

## Notes

- The part of the restart criterion about sending holds already (`RestartedStreamIsNotAnnouncedAgain`); only the content of the continued message is new.
- The behavior while a notification is paused follows from the concept: events have no effect during a pause, so the application does not know whether the stream still runs. A notification that is never resumed therefore keeps a message that says "live".
- A stream that started less than five minutes before the application starts again is not ended by the first reconciliation, because Twitch may not list it yet. The repetition after five minutes closes it (existing rule in `CompareOfflineAsync`).
- The reconciliation can end a stream shortly before its event arrives. The message then first shows no duration and gets it with the event; `EndAsync` already allows this.
- That an edit notifies nobody is known behavior of Discord clients. Its API documentation describes only how the mentions are rebuilt, and no test here can prove it.
- The maintainer was told about the behavior during a pause and about the single edit of messages from before this change, and did not object (`00-lead.md`).
- The prompts contained no intended solution.

## Revision

Answers of the maintainer (`00-lead.md`), all option A of `01-planner.md`:

| Answer | Addressed by |
|---|---|
| 1. Ended message: `Stream ended after ...` or `Stream ended`, no preview image, everything else stays | *Approach* (texts, step 3), concept 6.3, `EndReplacesStart`, `EndClosesMessage`, `MissedEndShowsNoDuration` |
| 2. A rejected change is shown at the notification and not repeated by itself; the next change or refresh catches up; a rejected closing is final | *Outcome* table, concept 6.4, `RejectedEditIsShown`, new test `RejectedClosingIsFinal` |
| 3. A changed text or mention applies with the next edit, without notifying anybody | Step 4 and the decision on allowed mentions, concept 6.4, `ChangedNotificationAppliesToMessage`, now also for the mention |

Clarified without a change of the behavior: step 1 leaves a missing channel to `EditAsync`, and step 3 states what an edit without a preview does.

## Follow-up candidates

- `README.md`, line 6, says that nothing is announced yet. This is outdated since #20 added the announcements, and the paragraph also does not mention the updates of this run.
