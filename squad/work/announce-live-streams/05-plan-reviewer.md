Role: plan-reviewer
Commit: d88e4e9d558515996db4b961fa56708ac64e311d
Verdict: revise

Reviewed: `04-planner.md` (plan revision 1) for #10.

## Findings
| # | Severity | Plan section | What is wrong | Evidence | Suggestion |
|---|---|---|---|---|---|
| 9 | blocking | *Notes*, "A bot that was removed from the server"; `ServerMessageSender`, status table (`server not received yet` is `NotAvailable`) | The plan says that a removed bot cannot be distinguished from one that has not received the server yet. It can. Being removed does not resolve itself, so answer 5 makes it final, but the plan keeps trying every minute and announces the stream when the bot is invited again while it is live. The page also shows `The bot is not connected to Discord.` while the bot is connected. | Probe with Discord.Net 3.20.2 and the existing stubs. Server not received yet: `GetGuild` returns the server, `CurrentUser` is `null`. Bot not on the server (from the start, or after `GUILD_DELETE`): `Connected`, and `GetGuild` returns `null`. Outage of the server (`GUILD_DELETE` with `unavailable`): the server and its channel stay known. While connected, the first state was never seen as `null`. | Treat "connected, and the server is `null`" as `Rejected`; keep `NotAvailable` for "not connected" and "known without its member". Add a row for each to `ServerMessageSenderTests` (`DiscordGatewayStub` without a server gives the first). For the text, see *Maintainer questions*. |
| 10 | blocking | *Notes*, "Event given up"; *Concept and documentation*, 6.4 | A stream whose start arrived as an event is not announced when that event was given up and the reconciliation records the stream 15 minutes or more after its start. This contradicts answer 1 and the sentence the plan adds to concept 6.4 ("announced as long as the stream is live, also when the announcement is delayed"). The exception is only in the notes of the handover, neither in the concept nor asked. Its reason, that a new mark on given-up events would be needed, does not hold. | `TwitchEventService.HandleFailureAsync` gives up after three attempts when the event is older than ten minutes. This happens in a Twitch API outage, and within seconds when the application starts more than ten minutes after storing the event and Twitch does not answer the first three attempts. `GiveUpAsync` only sets `ProcessedAt`. The event with its stream ID stays in `TwitchEvents` for a day (`EventRetention`), and the recorder already reads stored events by stream ID (`FindStoredEndAsync`). | Let the stored start event of the same stream ID decide the origin in `StartAsync`, and define what that means for an event that was processed while the notification was paused. Add an announcer test: event given up, recorded by the reconciliation after more than 15 minutes, one message. If the plan keeps the exception instead, it is a question for the maintainer and belongs in concept 6.4 and `docs/twitch.md`. |
| 11 | note | `TwitchAnnouncer`, "Up to 15 minutes the record is trusted" | A stream that is already over can still be announced, with its mention, when the notification was paused before the message was sent, the stream ended meanwhile, and the notification is resumed within five minutes of the start. The end was not received while paused, and the reconciliation after resuming does not close such a recent record. | `TwitchReconciler.CompareOfflineAsync` skips records whose `LiveSince` is less than `AnswerDelay` ago. | Rare and short. Name it under *Notes*, or accept it knowingly. No additional request is needed for the normal case. |
| 12 | note | `SendTestAsync` | Only `AnnounceAsync` is protected against cancellation. `Notifications` passes `HttpContext.RequestAborted`, so closing the page during the request cancels it. The plan does not say whether that is `Unknown` or no result, and storing `LastError` with the same token would fail. | `Notifications.razor.cs`, `ApplyAsync`; status table, "timeout". | Say that a cancellation by the caller is passed on and changes nothing, or complete the request like an announcement. |

## Previous findings
| # | State | Reason |
|---|---|---|
| 1 | closed | `CreateWithoutWaiting` with `RetryMode.AlwaysFail`; it matches the probe in `03-plan-reviewer.md`. Both cases have a test |
| 2 | closed | A discovered restart always sets the deadline. `DiscoveredRestartIsOnlyAnnouncedWhenRecent` isolates the deadline from the confirmation by Twitch |
| 3 | closed | Follows answer 5, and is stated in concept 6.4 and `docs/twitch.md`. Finding 9 is a separate case of the same rule |
| 4 | closed | `TestMessageIsSent` asserts the JSON of the request for `@everyone` and a role, with the same mention in the text |
| 5 | closed | Both tests are named, feasible with `Gate` and `DatabaseFailureInterceptor`, and fail without their mechanism |
| 6 | closed | Connection checked before sending; the remaining window is named |
| 7 | closed | Planned for `docs/twitch.md` |
| 8 | closed | Behavior defined; `UnconfirmedAnnouncementStaysPending` covers both cases |

## Maintainer questions
1. **Which error is shown when the bot is not a member of the server anymore?** (finding 9; the accepted texts have none that fits)
   - A (recommended): a new text, `The bot is not a member of the server.` It names the cause.
   - B: the accepted text `The Discord channel does not exist anymore.` No new text, but the administrator looks for the wrong cause.

## Checked
- **Coverage**: compared every criterion and scope item of #10 (no comments) with the plan; each criterion has a named test. Finding 10 is a gap against answer 1, not against a criterion.
- **Premise**: read `TwitchEventService`, `TwitchStreamRecorder`, `TwitchReconciler`, `TwitchNotificationService`, `TwitchSettingsService`, `TwitchSignals`, `TwitchApiClient`, `Notifications.razor(.cs)`, `ServerDirectoryProvider`, `BotService`, `DiscordRequestOptions` and `Program.cs`. The described behavior holds except for findings 9 and 10: no follow-up after a start event today, credentials request a reconciliation when saved, the bot is registered before Twitch. #8 and #9 are closed (checked with the API).
- **Concept**: compared with 6.1 to 6.5, 7 and 8. The changes are listed, except for finding 10. Answers 2, 3 and 4 are reflected; answers 1 and 5 are, except for findings 10 and 9.
- **Conventions**: feature folders, logic in services, no blocking of the gateway, no new intent, one migration for both columns, no environment variable, page behind the administrator policy, English texts. `134144` is the sum of the three permissions.
- **Tests**: read `TwitchApplication`, `PenguApplicationFactory`, `DatabaseFailureInterceptor` and the Discord stubs; the planned tests are possible with the named extensions. The probe ran in a copy outside the repository.
- **Simplicity**: no new dependency or setting. The state, the deadline, the confirmation and the image check each have a stated need.
- **Open questions**: the plan has none; the question above follows from finding 9.
- Not repeated here: the planner's probes of a global `429`, simultaneous messages, `502` and the image server. Docker is not available, so no integration test was run.

## Follow-up candidates
_None._
