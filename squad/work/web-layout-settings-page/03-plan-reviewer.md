Role: plan-reviewer
Commit: d50c47f47aa2d6ffa23c7477715d7b75c739f980
Verdict: approve

Reviewed: `02-planner.md`. No finding blocks; the four notes are for the implementer.

## Findings

| # | Severity | Plan section | What is wrong | Evidence | Suggestion |
|---|---|---|---|---|---|
| 1 | note | Approach, *Settings page* / *Twitch settings* | The plan does not say where the rule "a secret is required while none is stored" is evaluated. In the page it would be a rule in a Razor component, while `SaveAsync` would accept a client ID alone without telling the caller. | `AGENTS.md`, *Thin entry points*: "The logic lives in services". The signature `Task SaveAsync(string clientId, string? clientSecret, ...)` cannot report the case. | Let the service decide or report it; the page only turns the result into the message. |
| 2 | note | Tests, `TwitchSettingsServiceTests.IncompleteCredentialsAreNotReturned` | The test only covers an empty database. The behavior the plan describes, `null` when *one* of the two is missing, stays unproved. | *Twitch settings*, `GetCredentialsAsync`, compared with the test's description | Also cover a client ID stored without a secret. |
| 3 | note | Tests, `MainLayoutTests` | The visibility of the links is only tested with the authorization double of bUnit, which gets its result from the test. That `AuthorizeView` applies the administrator policy of the application is not proved. | `AccountNavigationTests` shows the pattern (`SetAuthorized(name, state)`); the real default policy is set in `AccessServiceCollectionExtensions` | Assert the links in the existing `SignInTests.AdministratorsReachStartPage` and their absence in `OtherUsersSeeAccessDeniedPage`. Both run without Docker. |
| 4 | note | Approach, *Settings page* ("no redirect") | Reloading the page after saving sends the form again, including the secret. An old tab could so overwrite newer credentials, after the browser's confirmation. | Consequence of answering the `POST` with the page | Acceptable; the implementer may keep it. A redirect would need another way to show "The settings were saved." |

## Previous findings

_N/A._

## Maintainer questions

_None._

## Checked

- **Coverage**: compared the three criteria and four scope items of #7 (no comments) with the plan. Each criterion has a named test. The check of the Twitch credentials and the Twitch state are in the scope of #8, the live channels in the scope of #9, as the plan says.
- **Premise**: read the components, `Program.cs`, `app.css`, the access and database infrastructure and the tests the plan names; they are as described. #5 and #6 are closed.
- **Premise, form**: a throwaway page in a scratch clone, posted through `PenguApplicationFactory`. `EditForm` writes the handler and antiforgery fields, the plain password field fills `Input.ClientSecret`, and neither the answer to a valid or a rejected `POST` nor `LogCollector` at trace level contained the secret. `AuthorizeView` showed its content to the administrator. Saving to a database was not part of the page.
- **Premise, image**: Docker Hub returns the planned digest for the tag `160.0.8195.45`, as an index. `DockerImage` of Testcontainers 4.17.0 parses the reference with tag and digest. Starting the container was not tried, because Docker is not available; the first run is in CI.
- **Concept**: 4.2, 5, 7 and 8 agree with the plan; no concept change is needed. Hiding the links from everybody but administrators fits 5, and the endpoints stay protected by the fallback policy.
- **Conventions**: feature folder, migration, no environment variable, no intent or permission, secret encrypted, English texts. `EndpointAccessTests` enumerates the endpoints with their methods, so it covers `GET` and `POST` of `/settings`. See #1 for thin components.
- **Tests**: the iframe measurement was repeated with the Chrome of the sandbox and a hand-written page with the planned navigation, form and a name of 32 characters: 360 with the styles, 491 without any, 516 for a 500 pixel wide element. So the test detects a broken layout. Its DevTools part was not repeated. The tests that need the database are integration tests.
- **Simplicity**: one service for two settings, no cache, no generic store, no new package. `GetCredentialsAsync` has no caller in the application until #8, but the first criterion cannot be proved without it.
- **Open questions**: both answers in `00-lead.md` (option A each) match the options in `01-planner.md` and are followed in the plan. The remaining texts and the required secret are stated openly in the plan.

## Follow-up candidates

_None_ beyond the one in `02-planner.md`.
