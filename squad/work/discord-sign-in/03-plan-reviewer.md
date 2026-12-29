Role: plan-reviewer
Commit: 52113bb58af4c2eaf63beb7a5af7d1ab31a9b4c6
Verdict: revise

One issue: #6. Reviewed plan: `02-planner.md`. One blocking finding, a missing test; the approach itself holds.

"Measured" marks what this review ran in throwaway projects outside the working tree (.NET 11.0.1, Discord.Net 3.20.2): a console project with a replaced `IRestClient`, and a copy of the repository on Kestrel with cookie authentication, the fallback policy and the pipeline order of section 4.

## Findings

| # | Severity | Plan section | What is wrong | Evidence | Suggestion |
|---|---|---|---|---|---|
| 1 | blocking | Tests; sections 2 and 3 (criterion 2) | No named test proves the ten-second limit of the requests to Discord, although the five-minute bound rests on it. `AccessOptionsTests` only adds up constants, and `AdministratorServiceTests` covers failures, not a request that never answers. Leaving the limit out would pass every named test. An open page would then wait on the shared request for as long as Discord does not answer, and the permission would not be decided again | The plan's own worst cases contain "+ 10 s". Measured with a stub that never answers, and one that always answers 502: `Rest.GetGuildAsync` was still running when the token of `RequestOptions` was cancelled, and ended only then | Name a test in which the stub accepts the request and never answers, and which asserts that the answer comes within the limit and access is then denied. The limit has to be adjustable or driven by the `TimeProvider`, so that the test does not wait ten real seconds |
| 2 | note | Section 2, `ServerAdministratorSource` | The retry mode of the requests is not stated. With the default, Discord.Net repeats a 502 at once, without a delay, until the token is cancelled. One check during an outage becomes a burst of requests, against the plan's aim to protect the rate limit | Measured with a stub without latency and a limit of 3 s: 750 requests with the default, 1 with `RetryMode.AlwaysFail`. 500 fails at once in both cases | Decide the `RetryMode` in the plan. It also decides which failure the stub can simulate without waiting for the limit |
| 3 | note | Section 3, `AccessMonitoringMiddleware`; `EndpointAccessTests`, `AccessMonitoringTests` | "Reconnecting is authorized again and gets 401" does not hold for the negotiation. An anonymous `POST /_blazor/negotiate` answers 400: the 401 is re-executed as a POST to `/not-found`, which fails the antiforgery check. The request is still rejected | Measured: `GET` on `/_blazor`, `/_blazor/negotiate` and `/_blazor/refresh` gives 401, `POST` gives 400. These endpoints carry no method metadata, so "its own method" is undefined for them | State which method the test uses for endpoints without method metadata, and correct the statement. Accepting 400 generally in the test would weaken it |
| 4 | note | Acceptance criteria, "other servers are ignored" | `OnlyConfiguredServerIsServed` tests `DiscordOptions.IsConfiguredServer`, not that `BotService` calls it. It passes when interactions of other servers are still answered. The call of `SlashCommandRegistration` from `OnReadyAsync` is unproven in the same way | `PenguApplicationFactory` removes `BotService`, and no named test runs it | Either find a testable place for the decision, or say in the plan that the wiring is not covered, so that the reviewer checks it by reading |
| 5 | note | Tests, `SecretsTests` | The test claims to collect the logs "during the start", but the factory always removes `BotService`, the only component that signs in with the token | Measured with the real client: malformed but accepted tokens (`abc.def` style) are not quoted in the log; a token with a quotation mark is quoted in the `FormatException`, as the plan says. So the plan's validation closes the known leak | Include the start of the bot with replaced REST and WebSocket providers, or describe the coverage as it is |
| 6 | note | Section 3, options, `prompt=none` | After signing out, one click signs the same Discord account in again. Somebody on the access denied page with the wrong account cannot choose another one in Pengu and has to change it at Discord | Discord documentation of OAuth2: `none` skips the authorization screen for users who already agreed. It does not say what happens to users who have not agreed yet; the plan does not mark this as verified | Keep it, but mention the change of account in the notes or on the access denied page, and check the first sign-in against Discord before the release |
| 7 | note | Section 3, `AdministratorService` | The entries have no stated expiration. Any Discord user can sign in, so the cache grows with every user until the next restart | "Keeps one entry per user in `IMemoryCache`" without a lifetime | State a lifetime of at least `MaximumAge` |
| 8 | note | Section 5, logo | The maintainer asked for "the logo"; the plan uses the favicon | `git ls-files` shows `wwwroot/favicon.svg` as the only picture | Reasonable. The lead should name it in the pull request, so that the maintainer can supply another one |

## Previous findings

_N/A._

## Maintainer questions

_None._

## Checked

- **Coverage:** each of the five criteria is mapped to a named test; criterion 2 is incomplete (#1). The scope items are covered with the limits of #4. The callback `/sign-in/callback` is handled by the authentication middleware and is no endpoint, so `EndpointAccessTests` does not list it; `SignInTests` covers it.
- **Premise, existing code:** read `Program.cs`, `Infrastructure/*`, `Components/*` and all tests. The described branches, validations and texts exist. #5 is closed, and the keys are persisted by `AddPenguDatabase`.
- **Premise, required settings (measured):** with a missing and a malformed setting at once, the start fails with an `AggregateException` that still contains the complete message on the missing settings, also when the constructor of a hosted service reads the malformed options.
- **Premise, access (measured):** anonymous `/` and an unknown path redirect to `/sign-in?returnUrl=...`; `/app.css`, `/sign-in`, `/not-found` and `/health` are reachable. A signed-in user without the permission is redirected to `/access-denied`. An administrator gets 404 for an unknown path. All endpoints of Blazor fall under the fallback policy.
- **Premise, connection (measured):** `HttpContext.Abort()` after 1.5 s closed a WebSocket to `/_blazor` after 1.51 s; an anonymous WebSocket gets 401.
- **Premise, components (measured):** `[SupplyParameterFromQuery]` works in a component of the layout; `<AntiforgeryToken />` renders with `UseAntiforgery`; a cross-site `POST` reaches the handler of `/sign-out`, where `IsRequestValidAsync` gives false, and true with the token.
- **Not repeated:** the renewal of the cookie, the behavior of the test server on an abort, and the container with a rejected token were taken from the plan.
- **Time bound:** recalculated. With the limit, the worst case is 3 min + 1 min + two limits of 10 s, about 4 min 20 s, slightly more than the plan states and below five minutes.
- **Concept:** sections 3, 4.1, 5 and 7. The changes to 5 and 7 are listed. Denying access when Discord cannot be asked follows from the five-minute rule. The not found page as one of the error pages contains no data.
- **Maintainer answers:** both are met: start screen with the logo and the button in the navigation bar; 14 days without use with a persistent cookie.
- **Conventions:** no new intent, permission, package or environment variable outside concept 4.1; no change of the model; logic in services and code-behind files; texts in English.
- **Simplicity:** the built-in OAuth handler and policies are used; no smaller mechanism was found that also ends open connections.
- **Open questions:** none is needed. Notes #6 and #8 are for the pull request.
- The prompt carried no intended solution. It passed on the maintainer's two chat answers as background; `00-lead.md` records the same.

## Follow-up candidates

_None._
