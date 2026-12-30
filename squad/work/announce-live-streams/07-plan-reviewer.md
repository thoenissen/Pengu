Role: plan-reviewer
Commit: eda33b9a35a74b6fb760b129b361d6fb19621573
Verdict: approve

Reviewed: `06-planner.md` (plan revision 2) for #10.

## Findings
| # | Severity | Plan section | What is wrong | Evidence | Suggestion |
|---|---|---|---|---|---|
| 13 | note | `TwitchAnnouncer.AnnounceAsync`, steps 2 and 4 | The deadline of a discovered stream is only checked when the pending records are read. The claim checks live, state and pause, but not the deadline. Between the two are the requests for the images, and all earlier announcements of the same pass. A discovered stream can therefore be announced after the 15 minutes of criterion 3. | Step 4 lists the `WHERE` without the deadline. The plan names up to about 40 seconds per notification when a service does not respond, and announcements are sent one after the other. | Add "deadline empty or later than now" to the `WHERE` of the claim. It needs no further state or request. |
| 14 | note | *Concept and documentation* | The plan adds an outgoing host, but `docs/operations.md` is not among the documents to change. An operator who restricts outgoing connections by this list would get messages without images. | `docs/operations.md`, line 60, lists `id.twitch.tv`, `api.twitch.tv` and `eventsub.wss.twitch.tv`; *Data and configuration* names `static-cdn.jtvnw.net` as new. | Add the host and its purpose there. |
| 15 | note | *Notes*, "Ended stream after a pause" | The note limits the announcement of a stream that is already over to a pause and to five minutes after the start. It is also possible between 5 and 15 minutes after the start, when the end was missed (restart, lost session, pause) and the reconciliation fails because Twitch does not answer. | Only a start at least 15 minutes ago is confirmed by Twitch. `TwitchReconciler.CompareStreamsAsync` changes no record when `GetStreamsAsync` fails, and the announce step runs in the same pass. | Rare, and in line with "up to 15 minutes the record is trusted". Accept it knowingly, or skip the announcement while the last reconciliation has failed. |

## Previous findings
| # | State | Reason |
|---|---|---|
| 1 to 8 | closed | Closed in `05-plan-reviewer.md`; the solutions and their tests are still in the plan |
| 9 | closed | Connected without the server is `Rejected` with the text of answer 6; the states that pass by themselves are `NotAvailable`. Tests: `ServerMessageSenderTests.ServerStateDecides`, and the removed bot in `TwitchAnnouncerTests.RejectedAnnouncementIsFinal` |
| 10 | closed | A start whose event was given up counts as coming from an event, as the lead decided. Events processed while paused, and events of a deleted notification, are defined, stated in concept 6.4 or in the plan, and tested. The limit of one day is in concept 6.4 |
| 11 | closed | Accepted knowingly with a reason; finding 15 only completes the description |
| 12 | closed | Cancellation is defined for both paths; `ClosedPageDoesNotCancelTestMessage` covers both sides of the request |

## Maintainer questions
_None._

## Checked
- **Coverage**: compared every criterion and scope item of #10 (no comments) with the plan; each criterion has a named test. All six answers and both decisions in `00-lead.md` are reflected.
- **Premise, Twitch**: read `TwitchEventService`, `TwitchStreamRecorder`, `TwitchReconciler`, `TwitchNotificationService`, `TwitchSignals`, `TwitchOptions`, `TwitchStream`, `TwitchEvent`, `Notifications.razor(.cs)` and `PenguDbContext`. `GiveUpAsync` reads the user ID and only sets `ProcessedAt`, so the mark fits there. Deleting a notification deletes its streams but not its events, so the stored event alone would announce a channel again that was added again; the ID in the mark is needed. An event that waits while the reconciliation records its stream takes the branch `isOutdated`, where the plan clears the deadline. #8 and #9 are closed (checked with the API).
- **Premise, Discord**: decompiled `DiscordSocketClient` and `ConnectionManager` 3.20.2. `READY` replaces the state with all listed servers before the client becomes `Connected`; only `GUILD_DELETE` without `unavailable` removes a server; an outage only sets `IsConnected` to `false`; `RESUMED` sets it again; `GUILD_CREATE` with `"unavailable":false` ignores an unknown server. The table of states and the notes on the stub hold.
- **Concept**: compared with 6.1 to 6.5, 7 and 8. The changes are listed, including the new columns.
- **Conventions**: feature folders, logic in services, no blocking of the gateway, no new intent, one migration for all three columns, no environment variable, page behind the administrator policy, English texts.
- **Tests**: read `TwitchApplication`, `TwitchEventTests`, `DatabaseFailureInterceptor` and the Discord stubs. The new tests for findings 9, 10 and 12 are possible with the named extensions and fail without their mechanism; `SynchronizeAsync` also covers the third step of the loop.
- **Simplicity**: no new dependency or setting. The additional column has a stated need that the existing data does not cover.
- **Open questions**: the plan has none and takes no decision of the maintainer silently. The rule for events processed while paused keeps today's behavior and is added to concept 6.4.
- Not repeated here: the probes of rate limits, `502`, the image server and the serialization of allowed mentions, which earlier handovers report. No test was run, because the plan changes no code; Docker is not available.

## Follow-up candidates
_None._
