Role: implementer
Commit: 7ee36fb3f34e001881c8f61662f8d0414bc7e0d8
Verdict: done

One issue: #6. Implements `04-planner.md` with the notes #9 and #10 of `05-plan-reviewer.md`. The prompt carried no intended solution; the maintainer's two chat answers came along as background and match `00-lead.md`.

## Changes

Paths are below `src/Pengu` unless they start with `docs` or `tests`.

| File | What changed | Criterion |
|---|---|---|
| `Infrastructure/Access/DiscordAuthenticationHandler.cs`, `AccessServiceCollectionExtensions.cs`, `AccessEndpoints.cs` | OAuth2 sign-in, cookie (14 days without use), policies, challenge and sign-out endpoints | 1, 3 |
| `Infrastructure/Access/AdministratorService.cs`, `AdministratorCheck.cs`, `AdministratorAuthorizationHandler.cs`, `AdministratorRequirement.cs`, `ClaimsPrincipalExtensions.cs`, `AccessOptions.cs` | Permission check on every request, reuse, shared and time-limited requests | 1, 2 |
| `Infrastructure/Access/AccessMonitoringMiddleware.cs` | Ends open connections after a lost permission | 2 |
| `Infrastructure/Bot/ServerAdministratorSource.cs`, `DiscordApplicationProvider.cs`, `DiscordRequestOptions.cs` | Permission and client ID through the bot | 1, 2 |
| `Infrastructure/Bot/BotService.cs`, `BotStatus.cs`, `BotStatusProvider.cs`, `Components/Pages/Home.razor.cs` | Commands of the configured server only, others ignored, no state for a missing token | scope |
| `Infrastructure/Hosting/RequiredSettings*.cs`, `Infrastructure/Bot/DiscordOptions.cs`, `BotServiceCollectionExtensions.cs`, `Infrastructure/Database/DatabaseServiceCollectionExtensions.cs` | One message for all missing settings; malformed values do not reveal secrets | 4, 5 |
| `Program.cs` | Order of the pipeline, endpoints, public static files | 3 |
| `Components/Pages/SignIn.razor(.cs)`, `AccessDenied.razor`, `Error.razor`, `NotFound.razor`, `Components/Layout/*`, `wwwroot/app.css` | Start screen with the logo, access denied page, navigation bar with sign-in and sign-out | 1, 3 |
| `docs/concept.md`, `docs/architecture.md`, `docs/discord.md`, `docs/operations.md`, `README.md` | As listed in the plan | scope |

No migration; `dotnet ef migrations has-pending-model-changes` reports no changes.

## Deviations from the plan

Internal only:

- Two helper files the plan does not name: `DiscordRequestOptions` (the options shared by the requests to Discord) and `AdministratorCheck` (the cache entry; nested types are not allowed).
- `DiscordOptions.SectionName` is replaced by one constant per configuration key, which the required settings use as well.
- `SignIn.Failed` is a text instead of a `bool`, because the binding of a `bool` throws for any other value of the query.
- The production code and the tests were written together, not the tests first. The section *Tests* states how it was checked that they fail without the behavior.

## Tests

All tests of the plan exist under the names it gives. In addition:

- `SignInTests.ReverseProxyAddressIsUsed` completes a sign-in behind a proxy. The redirect address of the code exchange, not the one of the challenge, is what breaks when the authentication runs before the forwarded headers.
- `SignInTests.CallbackReadsClientId`, `SignOutTests.AnonymousRequestLeadsToStartScreen`.
- Note #9: `AccessMonitoringTests` completes the SignalR handshake and expects the end within 8 s.
- Note #10: `BotServiceTests.OnlyConfiguredServerIsServed` waits 500 ms after the answer.
- `AdministratorServiceTests.SimultaneousChecksShareRequest` holds the answer back and releases it, because Discord.Net sends requests of one kind one after the other, which would hide missing sharing.

Each of these removals was tried and reverted; the named tests failed:

| Removed | Failing tests |
|---|---|
| `AccessMonitoringMiddleware` | `LostPermissionEndsConnection`, `UnansweredRequestsEndConnection` |
| Limit of the request | `UnansweredRequestEndsWithinLimit`, `UnansweredRequestsEndConnection` |
| Sharing of requests | `SimultaneousChecksShareRequest`, `UnansweredRequestEndsWithinLimit` |
| Sliding expiration of the cache | `UnusedEntriesAreRemoved` |
| `RetryMode.RetryRatelimit` | `BadGatewayIsNotRepeated` |
| Check of the server for interactions | `OnlyConfiguredServerIsServed` |
| Removal of the global commands | `CommandsAreRegisteredForConfiguredServer` |
| Renewal after one hour; persistent cookie | `SignInLastsFourteenDays` |
| Explicit `UseAuthentication` and `UseAuthorization` | `ReverseProxyAddressIsUsed`, `NegotiationIsRejected` |
| Protection of the pages | `EndpointAccessTests` and others |
| `IsLocalUrl` | `OnlyLocalReturnUrlIsFollowed` |
| Client ID in the callback | `CallbackReadsClientId` |
| Antiforgery check | `RequestWithoutTokenKeepsSignIn` |
| Validation of the token | `MalformedTokenIsNotRevealed` |

## Checks run

- `dotnet tool run reihitsu-format --check`: 0 of 73 files need formatting.
- `dotnet build -c Release --no-incremental`: 0 warnings, 0 errors.
- `dotnet test -c Release --filter "Category!=Integration"`: 84 passed, 0 failed, three times in a row.
- Not run: the integration tests, because Docker is not available. This includes the changed `ContainerImageFixture` and `ContainerServesWebInterfaceOnHttpPort`.
- Started the application against a local PostgreSQL 16 with the token `placeholder`: it keeps running after Discord rejects the token with 401, `/health` answers 200, `/` redirects to `/sign-in?returnUrl=%2F`, `/sign-in/discord` to `/sign-in?failed=true`. The start screen was looked at in Chrome at widths of 1000 and 500 pixels.
- Not verified: a sign-in at the real Discord, including the confirmation page and the change of account.

During the work, two things reached the real Discord: the start above with the placeholder token, and a first version of `AccessMonitoringTests`, whose client followed the redirect to the authorization page. The client of the tests no longer follows redirects.

## Repairs

_N/A._

## Follow-up candidates

- `wwwroot/favicon.svg` is now shown large as the logo. Its white eyes have no pupils and merge with the white belly, which is only noticeable at this size.
