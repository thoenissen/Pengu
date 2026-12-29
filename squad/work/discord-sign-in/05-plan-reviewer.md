Role: plan-reviewer
Commit: 0a37b1c2de34a485e9c4ecbfb7a5a5edd47a175c
Verdict: approve

One issue: #6. Reviewed plan: `04-planner.md` (revision 1). No blocking finding remains. Notes #9 and #10 concern how two tests are written; the implementer needs them.

"Measured" marks what this review ran in throwaway projects outside the working tree (.NET SDK 11.0.101, Discord.Net 3.20.2): a console project with a replaced `IRestClient` and `IWebSocketClient`, and a copy of the repository with extra options validators and an OAuth scheme.

## Findings

| # | Severity | Plan section | What is wrong | Evidence | Suggestion |
|---|---|---|---|---|---|
| 9 | note | Tests, `AccessMonitoringTests` | The server closes a WebSocket to `/_blazor` on its own after 15 s when the client sends no SignalR handshake. A test that waits longer than that for the closing passes without `AccessMonitoringMiddleware`, and `UnansweredRequestsEndConnection` also passes without the request limit. The plan states no upper bound for the wait | Measured without any monitoring: 101 at once, `Handshake was canceled.` after 15.1 s, then a close frame | Send the handshake, or assert that the connection ends well below 15 s. The reviewer should confirm that both tests fail with the middleware removed |
| 10 | note | Tests, `BotServiceTests.OnlyConfiguredServerIsServed` | "After the answer to the last one, it is the only `callback` request" relies on the order of the answers, but interactions run concurrently. Without the check of the server, the test could occasionally pass. With the check it is stable | Measured without the check: three callbacks, sent in the order 2, 1, 3 | Keep the test. Waiting briefly after the last answer before asserting makes it reliable in both directions |
| 11 | note | Section 3, failures | `/sign-in?failed=true` carries no `returnUrl`, so a user who tries again after a failure lands on `/` instead of the address first requested. Cancelling keeps it, through the `ReturnUrlParameter` of the OAuth options | Section 3 names the redirect target without `returnUrl`; read, not measured | Optional: pass `returnUrl` on, or accept it as it is |

## Previous findings

- #1 closed – `RequestTimeout` belongs to the shared request and can be shortened. `UnansweredRequestEndsWithinLimit` returns within a guard only when the limit exists. Measured: a request that is never answered ends when its token is cancelled (702 ms with a limit of 700 ms).
- #2 closed – `RetryMode.RetryRatelimit`. Measured: a 502 fails after 1 request, the default sent about 249,000 in 0.4 s; a 429 with a reset after 1 s succeeds with the second request.
- #3 closed – the statement is corrected, `GET` is fixed for endpoints without method metadata, 400 is not accepted there, and the `POST` has its own test with an administrator as the counterpart.
- #4 closed – the tests run the real `BotService`. Measured: with a gateway stub as described, the client becomes ready, and interactions of an unknown server and direct messages reach `InteractionCreated` and are answered when nothing filters them. Discord.Net does not hide a missing check. Remaining detail in #10.
- #5 closed – `SecretsTests` includes the start of the bot.
- #6 closed – `prompt=consent`, and the access denied page names the change of account. The behavior of the real Discord page is unverified, and the plan says so.
- #7 closed – sliding expiration of `MaximumAge`. Measured with a moved `MemoryCacheOptions.Clock`: the entry stays while it is used and is gone after `Compact(0)` once unused for longer.
- #8 closed – decided by the lead: named in the pull request.

## Maintainer questions

_None._ The confirmation of Discord at every sign-in (`prompt=consent`) is visible to users; `00-lead.md` records that the maintainer is told and can overrule it.

## Checked

- **Coverage:** each of the five criteria and each scope item is mapped to named tests; the documents of the issue are listed. Out of scope is stated and reasoned.
- **Premise, code:** read `Program.cs`, `Infrastructure/*`, `Components/*`, the test infrastructure and the changed tests; the branches, texts and validations the plan names exist. #5 is closed according to `00-lead.md`, and its result is in `AddPenguDatabase`.
- **Premise, permission (measured):** through `client.Rest`, the owner without roles and a member with an *Administrator* role give true; *Manage Server* and no role give false; an unknown member and an unknown server give `null`. `GetApplicationInfoAsync` sends one request for two calls.
- **Premise, registration (measured):** the registration for the server followed by `BulkOverwriteGlobalCommands([])` completes in `Ready` against the stub.
- **Premise, required settings (measured):** a validator over several keys gives one `OptionsValidationException` naming all missing ones. The OAuth scheme with an empty client secret adds no second failure at the start.
- **Not repeated:** the renewal of the cookie, the abort on Kestrel (measured in the previous review), the antiforgery behavior, the statuses of every endpoint, and the container with a rejected token.
- **Time bound:** recalculated from the rules of section 3: a failed check returns true only below `MaximumAge`, so 3 min + 1 min + two limits of 10 s, 4 min 20 s, below five minutes. `AccessOptionsTests` guards the defaults.
- **Concept:** sections 3, 4.1, 5 and 7. The deviations and additions are listed among the concept changes; none contradicts a domain rule.
- **Maintainer answers:** both are met: a start screen with the logo and the button in the navigation bar; 14 days without use with a persistent cookie.
- **Conventions:** no new intent, permission, package or environment variable beyond concept 4.1; no change of the model; logic in services and code-behind files; every page and endpoint outside the explicit list requires an administrator; texts in English.
- **Simplicity:** the revision removed two types that existed only for testability. `AccessOptions` is not bound to the configuration and adds no setting.
- **Open questions:** none is missing.
- The prompt carried no intended solution. The maintainer's two chat answers came along as background; `00-lead.md` records the same.

## Follow-up candidates

_None._
