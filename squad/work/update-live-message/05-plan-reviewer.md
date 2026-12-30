Role: plan-reviewer
Commit: 5b09212
Verdict: approve

## Findings

| # | Severity | Plan section | What is wrong | Evidence | Suggestion |
|---|---|---|---|---|---|
| 8 | note | *Decision: errors*, *Outcome* row `Rejected` | The decision covers a success that hides an error, but not the reverse: an error that comes back after it was cleared. When the bot loses access to a Discord channel during a stream and the administrator selects another channel, the test message goes to the new channel and clears the error. The next refresh still goes to the old channel, is rejected and shows the error again, every ten minutes until the stream ends. The text ("The bot lacks the permission View Channel in the Discord channel.") does not tell that it means the old channel, so the correction looks unsuccessful | `SendTestAsync` uses `notification.DiscordChannelId`, the plan edits in the stored `DiscordChannelId` of the record. `docs/twitch.md` line 77 says that the test message "confirms the correction and clears the error" | It follows from the maintainer's answer 2, so it is no open question. Mention it in the planned text of `docs/twitch.md`: the error can return while a message in the previous channel is still being updated |
| 9 | note | *One edit* step 4 | The second read of the notification is new in this revision, but no named test fails without it. `ChangedNotificationAppliesToMessage` changes the notification before the refresh starts, `PausedNotificationKeepsMessage` pauses before it | The announcer has such tests: `ChangeDuringPreparationIsUsed` and `ConditionsAreCheckedAgainBeforeSending` use `Twitch.OnRequest` at `PreviewRequest` | Add one test in the same way: changing the text and pausing during the check of the preview |
| 10 | note | *Decision: errors*, last sentence | `TwitchEventService` logs a temporary failure once per series, but gets only a `bool` from `UpdateAsync`, so its log entry cannot name the reason. The sender logs only `Unknown`, so the reason of a `NotAvailable` appears nowhere | `ServerMessageSender.SendAsync` logs only for `Unknown`; the announcer logs `result.Error` itself for `NotAvailable` | Accept it, or say where the reason is logged |

## Previous findings

- `#1` closed. One query defines the refreshable records (`Sent`, live, not paused) for the due condition and the wake-up. Went through every way to leave a refreshable record due while `UpdateAsync` returns `false`: skipped in step 4 (paused or deleted, so not refreshable anymore), `Missing` (state changes), `Rejected` (time stored). None is left. Two tests assert `null`.
- `#2` closed. Every refresh is sent, with the stored preview address if necessary. `RejectedEditIsShown` and `ChangedNotificationAppliesToMessage` refresh without a preview and would fail if it were skipped. The planned text of concept 6.4 matches.
- `#3` closed. The table in `docs/architecture.md` and the doc comment of `LastError` are listed.
- `#4` closed. In the concept changes, in `docs/twitch.md` and in the decisions of `00-lead.md`.
- `#5` closed. Transaction, order and shared method are named; `RejectionIsStoredCompletely` proves it.
- `#6` closed. Looked up again with a change of title or live state; `MissingBoxArtIsLookedUpAgain`.
- `#7` closed. Accepted with a reason; the delay stays limited by `MaximumRetryDelay` (one minute).

## Maintainer questions

_None._

## Checked

- **Coverage**: compared all six acceptance criteria of #11 (no comments) with the plan; each has a named test that asserts it. `RestartedStreamIsNotAnnouncedAgain` exists and covers restarts after 5 and 11 minutes. Out of scope is reasoned (#17, #18).
- **Premise, code**: read `TwitchAnnouncer`, `TwitchEventService`, `TwitchStreamRecorder`, `TwitchReconciler`, `TwitchImageService`, `TwitchMessageBuilder`, `TwitchSignals`, `ServerMessageSender`, `TwitchOptions` and the entities. The six places that change a record are complete, a continued record keeps its announcement state, and only `TwitchAnnouncer` uses `StoreErrorAsync`. Saving a text does not wake the loop; pausing, resuming and deleting do, through the reconciliation.
- **Premise, Discord.Net 3.20.2**: ran a probe of my own in a copy outside the repository. `ModifyMessageAsync` with `CreateWithoutWaiting` sends one `PATCH` with `components`, `flags` 32768 and `allowed_mentions` and reads nothing; without the explicit flag, `flags` is missing. 10008 and 10003 become `UnknownMessage` and `UnknownChannel`, 50001 and 500 an `HttpException`, 429 a `RateLimitedException`.
- **Concept**: compared with 6.1 to 6.5 and 8. The planned additions match the approach and the maintainer's three answers.
- **Conventions**: feature folder, scoped service, migration named, no new intent, permission, setting, environment variable or dependency, no secrets, no gateway handler touched, English texts.
- **Tests**: compared the planned support with `DiscordRestClientStub` (a `PATCH` gets 404 with code 10004 today, as stated), `TwitchApplication`, `TwitchServerStub`, `ManualTimeProvider` and `DatabaseFailureInterceptor`; the planned tests are feasible with them. `SynchronizeAsync` waits for the second pass, so the update step of the first one is complete. Integration tests could not be run, because Docker is not available. Gap: finding 9.
- **Simplicity**: one column more than before (`MessagePreviewAddress`), which replaces the exception for skipped refreshes. No smaller change closes `#2`.
- **Open questions**: none is hidden. Keeping the last preview image and counting the duration from the first start (as `Live since` already does) are stated in the concept changes.
- The prompt contained no intended solution.

## Follow-up candidates

_None._ The outdated line 6 of `README.md` is already listed in `00-lead.md`.
