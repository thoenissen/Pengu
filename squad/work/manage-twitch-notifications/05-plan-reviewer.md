Role: plan-reviewer
Commit: 1bf587998c8211e5994e60dc0578d22580341ee2
Verdict: approve

## Findings
| # | Severity | Plan section | What is wrong | Evidence | Suggestion |
|---|---|---|---|---|---|
| 5 | note | Tests, `SimultaneousAddsStoreOneNotification` | The test can pass without the handling of the unique violation. When one call has saved before the other compares the user ID, the second one is rejected by the ordinary comparison. The plan does not say how both calls get past the comparison | `AddAsync` compares after the lookup and before saving; two calls started together are not forced to overlap there. The criterion itself is still proved by `UnusableChannelIsRejected` | Hold both calls at the `INSERT` until both have reached it. `PenguApplicationFactory.DatabaseFailures` accepts an interceptor whose `Selector` runs before every command and can wait and return `false` |
| 6 | note | Tests, table of the integration tests | `NotificationPagesTests` and `LiveChannelsTests` are placed in `Components`, although the pages and `LiveChannels` are in `Features/Twitch`. The other test folders mirror `src/Pengu` | `tests/Pengu.Tests/Components` holds the tests of `src/Pengu/Components` only | Place both in `tests/Pengu.Tests/Features/Twitch` |

Both notes can be settled by the implementer without another revision of the plan.

## Previous findings
- #1: closed. `EditedValuesAreStored` changes Discord channel, mention and text and reads them back from the database, the list and the editor, including role to nobody with `MentionRoleId` cleared. `InvalidInputIsRejected` and `OnlyOfferedValuesAreAccepted` name both pages and assert that an invalid edit changes nothing.
- #2: closed. `ChangesRequestRepeatedReconciliation` covers the four changes, and that editing and a rejected add request nothing. It fails when `isRepeated` is left out, because `TryTakeReconciliationRequest` then returns `false` for it. The setup was checked in the code, see *Checked*.
- #3: closed. The new section of `docs/twitch.md` explains the warning, where to grant the permission and why the invitation does not contain it.
- #4: closed. *Out of scope* no longer assigns the message of a deleted notification to #11; `00-lead.md` and the plan list it as a follow-up candidate.

## Maintainer questions
_None._

## Checked
- **Coverage**: compared the five acceptance criteria and the five scope items of #9 (no comments) with the plan. Each has a named test that fails without the change. Test message and last error are in the scope of #10.
- **Premise**: #7 and #8 are closed. Read `TwitchSignals`, `TwitchReconciler`, `TwitchEventService`, `TwitchApiClient`, `TwitchTokenProvider`, `TwitchSettingsService`, `TwitchStreamRecorder`, `PenguDbContext` and the pages. The reconciliation creates and deletes the subscriptions from the active notifications, a request wakes its loop, and only new sessions, subscriptions and streams require a repetition on their own.
- **Test setup of #2**: with `Twitch` left `null`, `ReplaceTwitch` removes `EventSubService` and `TwitchEventService`, the only consumers of the request, and applies `ConfigureTwitch` last. `TwitchServerStub.Configure` matches its type and sets all three addresses. `SaveAsync` of the settings requests a reconciliation, so taking the pending request before each change is needed.
- **Test infrastructure**: `DiscordGatewayStub` sends no server, `TwitchServerStub` answers `/helix/users` with 404, `TwitchApplication` has no switch for the bot, `PageWidthTests` requires status 200 for raw route patterns, `GetPath` inserts `value.txt`. `SecretsTests` also requests raw patterns, but ignores the status, so the new route does not break it.
- **Concept**: compared sections 5 to 8. The additions to 6.1 and 6.2 are listed; the three maintainer answers in `00-lead.md` are adopted as given.
- **Conventions**: feature folders, code-behind, logic in services, static rendering, server-side check of posted IDs; the new pages fall under the fallback policy. No new intent, setting, dependency, environment variable or migration; the columns, the unique index and the cascade exist.
- **Documentation**: searched for statements that become outdated. `README.md` and `docs/architecture.md` contain the ones the plan names; no other was found.
- **Tests**: read every named test against its criterion; see #5. Database behavior is covered by integration tests.
- **Simplicity**: reuses the reconciliation, the settings form pattern, `DatabaseFailures` and the existing table. No smaller design found that meets the criteria.
- **Open questions**: the choices listed under *Notes* follow from #9, the concept or the maintainer's answers; none is decided silently.
- **Not repeated**: nothing was built or run for this review, and Docker is not available here. The planner's measurements of the gateway cache and the static forms were not repeated; `03-plan-reviewer.md` confirmed parts of them by decompiling the libraries.
- The prompt carried no intended solution, suspected cause or hoped-for verdict.

## Follow-up candidates
_None_ beyond the two that `00-lead.md` already lists.