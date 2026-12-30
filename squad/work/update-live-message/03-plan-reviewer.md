Role: plan-reviewer
Commit: 5e929b9
Verdict: revise

## Findings

| # | Severity | Plan section | What is wrong | Evidence | Suggestion |
|---|---|---|---|---|---|
| 1 | blocking | *Approach*, `TwitchMessageUpdater` and `TwitchEventService` | `GetTimeUntilRefreshAsync` returns `null` only "when no message is live". A live message of a paused notification is live, but `UpdateAsync` never edits it and never moves `MessageUpdatedAt`. Ten minutes later its remaining time is zero or negative for good, so `_nextUpdate` is always in the past and the loop runs without a pause, querying the database, until the notification is resumed. The same holds for a live record in the state `Deleted`. The plan guards against this kind of loop for failed records only, and no named test would notice it: `PausedNotificationKeepsMessage` counts edits, not passes | `ExecuteAsync` waits `Math.Max(0, next - TickCount64)`. The due query of the plan excludes paused notifications and other states than `Sent`; the description of `GetTimeUntilRefreshAsync` does not | State that the time is calculated over exactly the records that a refresh may edit (`Sent`, live, notification not paused). Assert it, for example that the method returns `null` ten minutes after pausing and for a record in the state `Deleted` |
| 2 | blocking | *One edit* step 3, *Outcome* row `Rejected` | The two rules contradict the maintainer's answer 2. After a rejection, the record claims that the message shows the new content. The next refresh is then "only the refresh is due", and without a preview it sends nothing and only stores the time. The rejected title or game stays wrong in the message, although answer 2 and the planned text of concept 6.4 promise that the next refresh brings it up to date. Every further refresh is skipped as well while no preview is found. For the same reason, a changed text or mention (answer 3) does not reach the message by a refresh | The database cannot tell a rejected edit from a successful one, so step 3 cannot make an exception. It is not only a short failure: `docs/operations.md` line 60 describes an installation without access to the image server as supported, and there no refresh would ever send anything. `RejectedEditIsShown` runs with a preview and does not notice it | Either always send the refresh and keep the image by storing the last preview address, which also stops a title change from removing the image; or make the skip impossible after a rejection. Extend `RejectedEditIsShown` by a refresh without a preview. Whatever remains skipped has to match the text of concept 6.4 |
| 3 | note | *Concept and documentation* | `docs/architecture.md`, section *Bot*, has a table of all states of `ServerMessageSender` and says "every result has one of these states". The plan adds `Missing` and `EditAsync` but lists only the section *Twitch* | `docs/architecture.md` lines 53 to 60 | Add the state, and what `Unknown` and `NotAvailable` mean for an edit. Adapt the doc comment of `TwitchNotification.LastError` ("could not be sent") too |
| 4 | note | *Decision: errors* | A user sees that the last error stays although a later edit succeeded. This follows the existing rule in `docs/twitch.md` ("the error stays until the next message succeeds"), so it is no open question, but it is missing in the planned text of concept 6.4 and the maintainer was not told | `00-lead.md` lists what the maintainer was told | Add it to the concept changes. The lead mentions it to the maintainer |
| 5 | note | *Outcome* row `Rejected` | Two updates are needed, the error at the notification and the content at the record. The plan does not say that they belong together. When the content is stored and the error is not, the error is lost for good | `TwitchAnnouncer.StoreResultAsync` uses one transaction and updates the notification first, because deleting a notification locks its records after it. `StoreErrorAsync` is private there | Name the transaction and its order, and where the shared `StoreErrorAsync` lives |
| 6 | note | *One edit* step 2 | `FindBoxArtAsync` returns `null` both when there is no box art and when Twitch did not answer. Stored as the box art of `MessageGame`, a short failure at the start leaves the image out until the game changes, also after the end | `TwitchImageService.FindBoxArtAsync` catches `TwitchApiException` and returns `null` | Accept and state it, or look a missing box art up again with the next change or the end, but not with a refresh |
| 7 | note | *Outcome* row `Unknown` | An unknown outcome is repeated without a limit, also for an ended stream and across restarts. `Classify` returns `Unknown` for every unexpected exception, so a permanent failure is repeated about once a minute, with a Twitch request each time when the game differs | `ServerMessageSender.Classify`, default case | Accept it knowingly, or say when it ends |

## Previous findings

_N/A._

## Maintainer questions

_None._ Finding 2 can be resolved within the answers that exist.

## Checked

- **Coverage**: compared all six acceptance criteria of #11 (no comments) with the plan. Each has a named test. `RestartedStreamIsNotAnnouncedAgain` exists and covers both the restart after five minutes and the one after more than ten.
- **Premise, code**: read `TwitchAnnouncer`, `TwitchEventService`, `TwitchStreamRecorder`, `TwitchReconciler` (comparison of the streams), `TwitchImageService`, `TwitchMessageBuilder`, `TwitchSignals`, `ServerMessageSender` and the entities. The six places that change a record are named correctly, `EndAsync` sets the time of a missed end later, and a continued record keeps its announcement state, so `Deleted` stays. #10 is closed.
- **Premise, Discord.Net 3.20.2**: ran a probe in a copy outside the repository. `ModifyMessageAsync` with the options of `CreateWithoutWaiting` sends one `PATCH` with `components`, `flags` 32768 and `allowed_mentions`, and no `GET`. 404 with code 10008 becomes `HttpException` with `UnknownMessage`; 429 with code 30046 (edits of old messages) becomes `RateLimitedException`, so `NotAvailable`.
- **Concept**: compared with 6.1 to 6.5 and 8. The deviations and additions are listed except finding 4. The planned text on the refresh does not match the approach (finding 2).
- **Conventions**: feature folder, scoped service, no new intent, permission, setting or environment variable, migration named, no secrets involved, no gateway handler touched.
- **Tests**: compared the planned support with `DiscordRestClientStub`, `TwitchApplication` and `ManualTimeProvider`. The stub answers a `PATCH` with 404 and code 10004 today, as the plan says. `RefreshWakesTheLoop` works, because the wait runs in real time and the due time on the manual clock. Gaps: findings 1 and 2. The tests with a database could not be run here, because Docker is not available.
- **Simplicity**: comparing needs fewer changes than flags in six places. No column is unnecessary. No new dependency.
- **Open questions**: all three answers in `00-lead.md` are folded in; finding 2 is the exception for answers 2 and 3.
- The prompt contained no intended solution.

## Follow-up candidates

_None._ The outdated line 6 of `README.md` is already listed in `00-lead.md`.
