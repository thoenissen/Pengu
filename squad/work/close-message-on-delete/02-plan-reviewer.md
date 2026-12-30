Role: plan-reviewer
Commit: e48992bfd4be7e64d4c17427fe4a19cd9a326539
Verdict: approve

## Findings

No blocking findings.

| # | Severity | Plan section | What is wrong | Evidence | Suggestion |
|---|---|---|---|---|---|
| 1 | note | Tests, `ReaddedChannelIsNotAnnouncedAgain` | "5 and 16 minutes after the start, each for a processed and a given-up event" is not possible for the given-up event with the existing helper. The event is given up 16 minutes after the start, and the test then advances the clock further. | `GiveUpStartAsync` in `TwitchAnnouncerTests` advances the clock by 16 minutes; `TwitchOptions.EventLifetime` is 10 minutes. | Count the minutes from the announcement, like the existing test. The case that reproduces the second problem of the issue is the processed event with 5 minutes; it must fail before the change. |
| 2 | note | Tests, `SimultaneousAddsStoreOneNotification` | The barrier waits for two `INSERT INTO "TwitchNotifications"` commands. After a deletion, only the call that takes over no row inserts, so the barrier runs into its timeout of 20 seconds and `meetings` stays 0. | `TwitchNotificationServiceTests.SimultaneousAddsStoreOneNotification` | Let the calls of the new case meet at the update that takes the marked notification over. |
| 3 | note | Concept and documentation | Two sentences of the concept that the plan does not list become incomplete: 6.3 (only `Stream ended` "when the end was missed") and 6.4 ("While a notification is paused, the message of a live stream stays unchanged until it is resumed"), although deleting a paused notification closes the message. | `docs/concept.md` 6.3, last bullet; 6.4, bullet about pausing | Add the deletion to both sentences. |
| 4 | note | Approach 1, 2, 4 | Comments that describe the hard deletion or a new ID after adding again become wrong. | "Deleting a notification locks its records after it" in `TwitchAnnouncer.StoreResultAsync` and `TwitchMessageUpdater.StoreResultAsync`; the summary of `TwitchStreamRecorder.HasGivenUpStartAsync` ("an earlier notification of the channel"); the summary of `TwitchNotificationService.DeleteAsync` | Update them with the change. The lock order itself stays required, because of adding again and the final removal. |
| 5 | note | Approach 4 | Concept 6.1 says today that deleting also deletes the recorded streams. The plan keeps them, and the notification, for two days or longer. It lists this as a concept change, but `00-lead.md` does not name it among what the maintainer was told. | `docs/concept.md` 6.1, last bullet; `00-lead.md`, Maintainer answers | It follows from the second criterion, so it needs no question. Name it in the pull request description. |

## Previous findings

_N/A._

## Maintainer questions

_None._

## Checked

- **Coverage**: each of the four criteria of #17 has an approach and, except for the concept, named tests. The exception to the first criterion (a rejected closing stays live) is the existing rule of concept 6.4 and was told to the maintainer according to `00-lead.md`.
- **Premise**: read `TwitchMessageUpdater`, `TwitchAnnouncer`, `TwitchReconciler`, `TwitchStreamRecorder`, `TwitchEventService`, `TwitchNotificationService`, `TwitchSignals`, `TwitchLastError` and `PenguDbContext`. The names and behavior in the plan hold. #9, #10 and #11 are closed.
  - The updater is the last step of the only loop that writes records, and the deletion wakes the loop, so a deletion at any point of a pass is followed by a closing in this pass or the next one.
  - Ended records are due regardless of their notification, and `CompareRecordedAsync` reopens a record without an end, so adding the channel again continues the message.
  - `StartAsync` never creates a second record for a stream ID that the notification has already, and nothing leads from `None`, `Sent` or `Deleted` back to `Pending`.
- **Queries**: built a scratch copy of the project with the property and the query filter, and captured the SQL with EF Core 11.0.1 and Npgsql 11.0.0. Ending the records, taking over, setting the deadline, marking and the final removal are one statement each. The filter also applies in the subquery and the join, and there was no warning. Nothing was executed against PostgreSQL, because Docker is not available.
- **Concurrency** (by reading, for the default isolation level): simultaneous adds lead to one takeover and one unique violation, which is caught already. Adding again and the final removal decide on the same row, so either the takeover or a new row wins. The locks are taken in the order notification, records.
- **Concept**: compared with 6.1 to 6.5 and 8. The deviations are listed as concept changes, except for finding 3. Both answers of the maintainer match the plan.
- **Conventions**: the logic stays in the services of the feature; there is a migration; no new intent, permission, environment variable or dependency; the gateway is not involved.
- **Tests**: compared with the existing test classes and helpers. `DeletedNotificationClosesMessage` and `ReaddedChannelIsNotAnnouncedAgain` (processed event, 5 minutes) fail with today's code by reading. The database tests are integration tests; `ModelMatchesMigrations` runs without Docker.
- **Simplicity**: closing in the web request and detaching the records were considered and rejected with reasons that hold in the code. `DeletionRetention` is needed, because the record has to survive the rest of the stream, and is no user setting.
- **Open questions**: both were the maintainer's and are answered.

## Follow-up candidates

_None._
