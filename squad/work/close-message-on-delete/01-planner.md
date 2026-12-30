Role: planner
Commit: d3ddc1fb1e6e3a8c3b34cc5012665ed667836daf
Verdict: open questions

The plan is complete for the recommended answer to both questions. Only another answer needs a revision.

## #17

### Goal

When an administrator deletes a notification during a stream, its Discord message is closed instead of showing "Live since" forever. The notification disappears from the web interface at once, whether or not Discord can be reached; the message is closed in the background as soon as Discord allows it. When the channel is added again while the stream is live, no second message is sent; the existing message becomes live again.

### Acceptance criteria

| Criterion | Met by | Test |
|---|---|---|
| After deleting a notification during a stream, its message does not stay "live" | Deletion only marks the notification; the updater ends its live records and edits their messages (Approach 1, 3) | `DeletedNotificationClosesMessage`, `DeletionDuringAnnouncementClosesMessage`, `EndBeforeDeletionIsShown` |
| A stream is announced at most once, also when the channel is deleted and added again while live | The records survive the deletion; adding the channel again takes over the marked notification with its records (Approach 1, 2) | `ReaddedChannelIsNotAnnouncedAgain`, `ReaddedChannelContinuesMessage` |
| A failure to change the message does not prevent the deletion | The deletion sends no request to Discord; the existing retry of the updater closes the message (Approach 1, 3) | `DeletionDuringOutageClosesMessage`, `RejectedClosingAfterDeletionIsFinal` |
| The concept describes the behavior | Changes of 6.1, 6.4 and 8 (see *Concept and documentation*) | Review |

The one case in which a message stays live is a **rejected** closing, for example because of a missing permission. That is the existing rule of concept 6.4 ("A rejected closing is not repeated"). The plan keeps it and documents it for deletions.

### Approach

**Decision: mark the notification as deleted and remove it later.** Closing needs the record (message ID, title, game, start) and the notification (text, mention, login), and at-most-once needs the record. Keeping both rows reuses the updater, its retries and the recorder.

Rejected alternatives:

- Closing inside the web request: it fails when Discord is not reachable, and it races with the loop of `TwitchEventService`. An announcement in state `Sending` would create a message after the deletion.
- Detaching the records from the notification: they would need copies of login, display name, text, mention and Twitch user ID.

**1. Deleting**

- `TwitchNotification`: new property `DateTimeOffset? DeletedAt`.
- `PenguDbContext`: `HasQueryFilter(notification => notification.DeletedAt == null)` on `TwitchNotification`. Every existing query, also inside subqueries and joins and for `ExecuteUpdate`, then treats a marked notification as missing: list, editor, live channels, pause, test message, events, subscriptions, reconciliation and announcements. No query can be forgotten. The unique index on `TwitchUserId` stays as it is, so there is at most one row per channel, marked or not.
- `TwitchNotificationService.DeleteAsync`: `ExecuteUpdateAsync` that sets `DeletedAt`, instead of `ExecuteDeleteAsync`. It keeps requesting the reconciliation, which also wakes the loop, so the updater runs in the same pass. Inject `TimeProvider`.
- `DeleteAsync` must **not** change the records. A reconciliation that read the notification before the deletion could set `IsLive` to true again afterwards. Only the updater ends them (3).

**2. Adding a deleted channel again**

`TwitchNotificationService.AddAsync`, after the validation, in one transaction:

1. `ExecuteUpdateAsync` with `IgnoreQueryFilters()` on `TwitchUserId == user.Id && DeletedAt != null`: clears `DeletedAt` and `LastError`, sets `IsPaused` to false and sets login, display name, Discord channel, mention, role and text to the new values. The affected row count decides: 0 means that there is none, so insert as today. This is safe against a simultaneous second add (the second one inserts and gets `AlreadyConfigured` from the unique index) and against the final removal.
2. For its records with `Announcement == Pending` and an empty `AnnouncementDeadline`: set the deadline to `LiveSince + AnnouncementLimit`. Otherwise a start event of the time before the deletion would lift the 15-minute rule of concept 6.4 for added channels. Inject `IOptions<TwitchOptions>`.
3. For its events: clear `GivenUpNotificationId`. Today the new ID of the added notification ensures that an event given up for the previous one does not count; the ID now stays the same.

The notification is locked before its records, which is the order that the comments in `TwitchAnnouncer` and `TwitchMessageUpdater` require.

The rest follows from existing code. When the stream is still live, `TwitchReconciler.CompareRecordedAsync` sets `IsLive` to true, and the updater edits the same message. A record in state `None`, `Sent` or `Deleted` is never announced again.

**3. Closing the message** (`TwitchMessageUpdater`)

- `UpdateAsync(CancellationToken)` starts with a new private step: set `IsLive = false` on every live record whose notification is not found by the filtered query. The foreign key guarantees that such a notification is marked. `EndedAt` stays empty, so the existing builder shows `Stream ended` without a duration. The updater is the last step of the single loop, so nothing in the pass can reopen the record afterwards. It also catches a record that was created or announced while the deletion took place.
- `GetDueStreams` needs no change: ended records are due regardless of the notification, also when it was paused.
- `FindNotificationAsync` uses `IgnoreQueryFilters()`, because the closing message needs the text and the mention.
- The check after the image requests also skips the edit when the notification was marked meanwhile and the loaded record is live (`IsPaused || DeletedAt != null`). The next pass, which the deletion requested, closes the message.
- Failures need no new code. `NotAvailable` and `Unknown` are repeated with increasing delays, also after a restart. `Rejected` counts as shown and is logged by the existing warning; storing the error at the marked notification has no effect because of the filter. `Missing` leads to `Deleted`.

`TwitchAnnouncer` needs no code change: its queries and its claim use the filter, and a message whose request had already started is stored as `Sent` and closed by the updater in the same pass.

**4. Final removal**

- `TwitchOptions`: new `DeletionRetention = 2 days`, because Twitch ends a stream after 48 hours, so the channel cannot be added again during the same stream later. This is no user setting.
- `TwitchReconciler`: new step "Deleting old notifications" next to `DeleteEventsAsync`, before the credentials are read, so it does not depend on them. `ExecuteDeleteAsync` with `IgnoreQueryFilters()` where `DeletedAt < now - DeletionRetention` and no record has `Announcement == Sent && IsMessageLive`. The records follow through the existing cascade. The second condition keeps a message closable after an outage of more than two days.

**5. Page**

`Notifications.razor`: the confirmation text changes to `Delete the notification for {name}? The message of a running stream then shows that the stream has ended.`

**Checked:** the query shapes of steps 1 to 4 were translated in a scratch project with the EF Core and Npgsql versions of the repository. All produce a single SQL statement, including `LiveSince + limit`, and EF Core logs no warning about the filter and the required foreign key. They were not executed, because Docker is not available.

### Discord surface

_None._ The edit uses the existing permissions.

### Data and configuration

- `TwitchNotification.DeletedAt` (nullable, `timestamp with time zone`), migration `AddTwitchNotificationDeletion`. The query filter causes no schema change. Existing rows are not deleted, so no data has to be converted.
- No setting and no environment variable.

### Concept and documentation

`docs/concept.md`:

- 6.1, last bullet: deleting asks for confirmation and closes the message of a live stream. The notification disappears at once; it and its recorded streams are removed after two days, or later while a message still has to be closed.
- 6.4, table: new row "Notification is deleted" with the reaction "The message shows that the stream has ended, without a duration when no end was recorded".
- 6.4, bullets:
  - A failure to change the message never prevents the deletion. A failure that passes by itself is repeated until the message is closed; a rejected closing is not repeated and only logged.
  - A channel that is added again within two days keeps its recorded streams: a stream is not announced a second time, and a message of the stream that is still live continues in its Discord channel. An announcement that was not sent yet follows the rule for discovered streams.
- 8, *Twitch notification*: add the time of the deletion (empty while it exists).

`docs/twitch.md`: the *Delete* sentence under *Manage the notifications*, and in *Announcements* what happens to the message on deletion and when the channel is added again.

`docs/architecture.md`, section *Twitch*:

- *Processing*: replace the sentence that the ID prevents counting the event of the previous notification.
- *Reconciliation*: final removal of deleted notifications.
- *Updating*: ending the records of deleted notifications, and why only this step does it.
- *Managing*: marking, query filter, taking over on adding.

### Tests

All are in `tests/Pengu.Tests/Features/Twitch` and carry `Category=Integration`, because they need PostgreSQL. They run only in CI here. Move the helpers `DeleteNotificationAsync` and `AddNotificationAsync` (like the page) from `TwitchAnnouncerTests` to `TwitchApplication` when `TwitchMessageUpdaterTests` needs them too. Write the first two tests first; they reproduce the two problems of the issue.

`TwitchMessageUpdaterTests`:

- `DeletedNotificationClosesMessage` (theory: active, paused): after deleting, one edit of the announced message contains `"Stream ended"` and neither `Live since` nor a preview image; ten more minutes cause no further edit.
- `ReaddedChannelContinuesMessage`: delete, wait for the closing, add again with another text and Discord channel. The edit goes to the same message in its old channel and contains `Live since` and the new text; still one message.
- `EndBeforeDeletionIsShown`: the end is recorded while edits fail, then the notification is deleted; the message shows `Stream ended after 5 min`.
- `DeletionDuringOutageClosesMessage`: edits fail with a lost connection; the deletion succeeds and the notification is not found anymore; after a restart with working edits, the message is closed. More than two days pass before, so the test also proves that an unclosed message delays the final removal.
- `RejectedClosingAfterDeletionIsFinal`: edits fail with status 403; the deletion succeeds, exactly one edit is requested and the log contains the rejection.
- `ChangeDuringPreparationIsUsed`: add the case of a deletion during the image request; the only edit is the closing one.

`TwitchAnnouncerTests`:

- `ReaddedChannelIsNotAnnouncedAgain` (existing): run it 5 and 16 minutes after the start, each for a processed and a given-up event. Replace the wait for another `NotificationId`, which no longer occurs, by waiting until the message is live again; assert one message and one record.
- `ReaddedChannelFollowsRuleForDiscoveredStreams` (new): the announcement waits for Discord, the notification is deleted and added again, then Discord accepts messages. 14 minutes after the start: one message. 16 minutes after: none.
- `DeletionDuringAnnouncementClosesMessage` (new): delete while the request to Discord is held back by `DiscordRestClientStub.Gate`; one message is created and then closed.
- `ConditionsAreCheckedAgainBeforeSending`: add the case `deletion`. The asserted state stays `Pending`.

`TwitchNotificationServiceTests`:

- `DeletingRemovesRecordedStreams` becomes `DeletingHidesNotification`: the deleted notification is neither listed nor found, the other one is unchanged, and the records of both still exist.
- `ReaddingReplacesValues` (new): a paused notification with an error is deleted and added again; it is active, has no error and has the new values, and `GivenUpNotificationId` of its event is empty.
- `SimultaneousAddsStoreOneNotification`: also after the channel was deleted.

`TwitchReconcilerTests`: `DeletedNotificationIsRemovedAfterTwoDays` (new): after 47 hours the row and its record exist (`IgnoreQueryFilters`), after 49 hours neither does; also without credentials.

`LiveChannelsTests`: a deleted notification with a live record is not listed.

`NotificationPagesTests.DeletingAsksForConfirmation`: the new text.

`MigrationTests.ModelMatchesMigrations` (runs without Docker) covers the migration.

### Out of scope

- Repeating a rejected closing. It would change the general rule of concept 6.4.
- Showing messages that still have to be closed in the web interface. The log contains the failure.

### Open questions

**1. What does the message show after its notification was deleted during a stream?** The issue leaves this open and names closing as an example.

- **A (recommended): `Stream ended`, without a duration.** The line Pengu already uses when it missed the end. Users see a closed message without a preview image; title, game and the button stay. The stream may in fact still be running for a while.
- **B: a new line**, for example `No longer updated`. Accurate while the stream runs, but a third state and a new text that users have to understand.
- **C: the message is deleted in Discord.** Nothing wrong remains, but the announcement, its reactions and a thread disappear, and adding the channel again could not continue it.

The answer includes the confirmation text of the page: `Delete the notification for {name}? The message of a running stream then shows that the stream has ended.`

**2. What happens when the channel is added again while the same stream is live?** The issue only requires that there is no second announcement.

- **A (recommended): the existing message becomes live again** and is updated until the end, with the new text and mention, without notifying anybody. It stays in its old Discord channel, also when another one is selected now.
- **B: the message stays closed**, and Pengu ignores the rest of this stream. The new notification first has an effect with the next stream.

Both have one consequence: when Discord had *rejected* the announcement, deleting the notification and adding the channel again no longer triggers a new attempt for this stream, which works today within 15 minutes of the start. This matches concept 6.4 ("not sent again, also not after the cause was corrected").

### Notes

- #9, #10 and #11 are closed, and their code is on the branch. No criterion is met already.
- With today's code, the second problem only occurs within 15 minutes of the start; later, the deadline of discovered streams prevents it. The existing test covers only 16 minutes.
- Today, a deletion while an announcement is being sent also leaves a live message, because its ID can no longer be stored. The plan covers this.
- When a stream restarts with a new Twitch ID between deleting and adding, the existing rule for an unknown end applies: the ten minutes count from the last time the stream was known to be live, which can be up to an hour before the deletion. The restart can then be announced as a new stream, like after a pause.
- An outdated page that still shows a deleted notification acts on the channel again after it was added again, because the ID stays the same.

### Revision

_N/A._

### Follow-up candidates

_None._

## Whole run

No build or test was run, because the plan changes no code. `docker info` fails here.
