Role: plan-reviewer
Commit: 973c3214ca2a7e60aebbcd5b1a2c3324e60268ac
Verdict: approve

## Findings

| # | Severity | Plan section | What is wrong | Evidence | Suggestion |
|---|---|---|---|---|---|
| 1 | note | Tests, `FailedNameRefreshDoesNotStopOtherSteps` | The test also passes when the new step is called without `RunStepAsync`. The step is the last one, so the subscription is restored and the start recorded before it fails, and `TwitchEventService` catches an exception that leaves `RunAsync`. What would be lost is the result of the run, for example the `FollowUpRequired` of the restored subscription. | `TwitchReconciler.RunAsync` returns `_result` only at its end; the `catch` in `TwitchEventService.ReconcileAsync` keeps only `TemporaryFailure` | Also assert the warning that `RunStepAsync` logs for this step (`application.Logs`), which proves that the failure was handled as the one of a step |
| 2 | note | Goal, "A failure to read the names has no effect on anything else" | This is stronger than the design. A temporary failure of the names alone repeats the whole reconciliation with delays of up to one minute, and a request that times out holds the loop, so announcements and message updates of that pass wait up to 10 s per 100 channels. Every existing step behaves like this, and the acceptance criterion is met. | `TwitchEventService.ReconcileAsync` and `ExecuteAsync`; `TwitchOptions.RequestTimeout`, `MaximumRetryDelay` | Keep the design. Do not carry the sentence of the goal into the concept or the architecture document; say that a failure does not prevent the other steps |

## Previous findings

_N/A._

## Maintainer questions

_None._

## Checked

- **Coverage**: each of the three acceptance criteria has a step in the approach and a named test. The second scope item (concept) is covered by the changes to 6.2 and 6.4. #18 has no comments.
- **Premise**: read `TwitchReconciler`, `TwitchApiClient`, `TwitchUser`, `TwitchEventService`, `TwitchNotificationService`, `TwitchMessageUpdater`, `TwitchAnnouncer` (uses of the names), `Notifications.razor`, `LiveChannels.razor` and the model configuration. The names are written only in `TwitchNotificationService.AddAsync`; list, overview and messages read them from the notification. `GetForChannelsAsync` splits after 100 IDs. `TwitchUserId` has a unique index, the names have none. `GetDueStreams` does not compare the names, so a rename alone causes no edit. #9 is closed as completed.
- **Concept**: 6.1, 6.2, 6.4 and 8 agree with the plan. The names in a running message follow the existing rule for a changed text; the plan lists the addition to 6.4.
- **Conventions**: no model change, so no migration; no environment variable, intent, permission, page or endpoint; the logic stays in services of the feature.
- **Concurrency**: `ExecuteUpdateAsync` on two columns, filtered by the ID of the notification, neither overwrites an edit in the web interface nor fails for a deleted notification.
- **Tests**: every new test fails without the change; see #1 for the limit of one. The tests that need the database are integration tests.
- **Existing tests**: searched the tests for exact request lists, request counts, `Requests[^1]`, `OnRequest` and `AddUser`. `SessionIsAssignedAfterWelcome` is the only one found that the additional request can break. The others count requests by name or only after `SynchronizeAsync`. `RenamedChannelCountsAsConfigured` runs without `TwitchEventService`, which `PenguApplicationFactory` removes when `Twitch` is not set, so its stored name stays.
- **Simplicity**: one API method on an existing helper and one step in an existing run; no new type, setting or dependency.
- **Open questions**: the plan has none, and none is decided silently. Including paused notifications follows from the first criterion, which names the list without an exception.
- Nothing was built or executed; `docker info` fails in this environment.

## Follow-up candidates

_None._
