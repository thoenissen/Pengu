Role: planner
Commit: 9e580ae14a6635062e4b1b8341540d6bebf94040
Verdict: plan ready

One issue: #6. This handover replaces `02-planner.md` completely. It contains the maintainer's answers from `00-lead.md` and addresses the review in `03-plan-reviewer.md`.

"Verified" marks what was tried in a throwaway copy of the repository outside the working tree (.NET 11.0.1, Discord.Net 3.20.2) or read in the source of Discord.Net 3.20.2.

## Goal

A visitor who is not signed in sees a start screen with the logo and a sign-in button in the navigation bar. Everything else requires a sign-in with Discord and the *Administrator* permission on the configured server; its owner has it implicitly. Signed-in users without it see the access denied page. A sign-in lasts until it was not used for 14 days, also after closing the browser. Somebody who loses the permission loses access within five minutes, also on a page that is already open. The bot offers its commands on the configured server only. An installation without all four required settings stops on startup and names the missing ones.

## Acceptance criteria

| # | Criterion | Met by | Test |
|---|---|---|---|
| 1 | Administrator and owner can sign in; a member with only *Manage Server* and a non-member see the access denied page | `ServerAdministratorSource`, `AdministratorAuthorizationHandler`, `DiscordAuthenticationHandler`, `/access-denied` | `SignInTests.AdministratorsReachStartPage`, `SignInTests.OtherUsersSeeAccessDeniedPage` (whole flow, real Discord.Net client and OAuth handler, only HTTP is replaced) |
| 2 | Access ends within five minutes, including an open interactive page | `AdministratorService` (limited reuse of a result, limited duration of a request to Discord), authorization on every request, `AccessMonitoringMiddleware` (ends open connections) | `AdministratorServiceTests` (including `UnansweredRequestEndsWithinLimit`), `SignInTests.LostPermissionEndsAccess`, `AccessMonitoringTests` (including `UnansweredRequestsEndConnection`), `AccessOptionsTests` |
| 3 | Anonymous requests to anything not public lead to the sign-in or are rejected; a test covers all endpoints | Fallback policy plus `AllowAnonymous` at each public endpoint | `EndpointAccessTests` |
| 4 | Stops on startup with one message that names all missing settings | `RequiredSettingsValidator` | `RequiredSettingsTests` |
| 5 | Neither token nor client secret in logs or pages | Validation of the token without quoting it, no logging of options | `SecretsTests` (including the start of the bot), `DiscordOptionsTests` |

Maintainer answers: start screen and navigation bar by `AccountNavigationTests` and `SignInTests.AnonymousVisitorSeesStartScreen`; 14 days by `SignInTests.SignInLastsFourteenDays`.

Scope items without a criterion: "slash commands for the configured server only" by `BotServiceTests.CommandsAreRegisteredForConfiguredServer`, "other servers are ignored" by `BotServiceTests.OnlyConfiguredServerIsServed`. Both run the real `BotService` against a replaced gateway.

## Approach

### 1. Required settings (`Infrastructure/Hosting`, `Infrastructure/Bot`, `Infrastructure/Database`)

- New `RequiredSettings` (empty options class) and `RequiredSettingsValidator : IValidateOptions<RequiredSettings>`, registered with `ValidateOnStart` by `AddPenguRequiredSettings`. The validator reads `IConfiguration` for the four keys of concept 4.1; empty and whitespace count as missing. Message: `The following required environment variables are not set: ConnectionStrings__Database, Discord__Token.`
- **Why one validator:** separate options validations are thrown as an `AggregateException`, not as one message. Therefore remove the "is not set" validation from `AddPenguDatabase`; its "does not contain a valid connection string" validation stays and already ignores an empty value.
- `DiscordOptions`: `Token` (string?), `ClientSecret` (string?), `ServerId` (ulong). Fill it with `.Configure<IConfiguration>` and `ulong.TryParse`, as `DatabaseOptions` does, not with `BindConfiguration`: binding an empty or malformed value to `ulong` throws before the validation can name the setting.
- Validations of `DiscordOptions`, with `ValidateOnStart`; both ignore an empty value, which the required settings report, and neither quotes the value:
  - `Discord__ServerId` is a positive number.
  - `Discord__Token` contains only `A-Z a-z 0-9 . _ -`. **This is needed for criterion 5.** Verified: with a stray quotation mark, `LoginAsync` throws `FormatException: The format of value 'Bot "<token>' is invalid.`, and the host logs it when `BotService` fails.

### 2. Bot (`Infrastructure/Bot`)

- `BotService`: remove the branch for a missing token. `OnInteractionCreatedAsync` returns without an answer when `interaction.GuildId` is not `DiscordOptions.ServerId`; this includes direct messages. There are no other event handlers for servers today.
- `BotService.OnReadyAsync` calls `_interactions.RegisterCommandsToGuildAsync(ServerId)`, then `_client.Rest.BulkOverwriteGlobalCommands([])`, and keeps its error handling. The second call removes the global `/ping` of earlier versions, which would otherwise stay on every server and appear twice on the configured one.
  - **No separate class for the registration or the check of the server:** the tests drive the real `BotService` through a replaced `WebSocketProvider` and `RestClientProvider`, which also proves the wiring (verified, see `DiscordGatewayStub`).
- `BotStatus.NotConfigured` is removed; `BotStatusProvider` no longer needs the options; `Home.razor.cs` drops the text.
- New `ServerAdministratorSource.IsAdministratorAsync(ulong userId, CancellationToken)`: `client.Rest.GetGuildAsync(ServerId)`, then `guild.GetUserAsync(userId)`, then `GuildPermissions.Administrator`.
  - Verified: the property covers the owner and the permissions of `@everyone`; *Manage Server* alone gives false; an unknown member gives `null`, hence false.
  - **REST instead of the gateway cache:** the cache holds other members only with the privileged intent `GuildMembers`. *Get Guild Member* needs no intent.
  - Both calls get the caller's token through `RequestOptions.CancelToken`; the limit of their duration is decided in section 3.
  - Both calls use `RetryMode.RetryRatelimit`. Verified: a 502 then fails after one request, whereas the default repeats it without a delay until the token is cancelled; a rate limit (429) is waited for within the limit instead of denying a sign-in at once, without a burst (two requests in 1.5 s with a reset after 1 s). A request that is never answered or waits for a rate limit ends when the token is cancelled.
  - A server that is not found (`null`) logs a warning that the bot is not a member of the server and gives false. Other failures are thrown.
- New `DiscordApplicationProvider.GetClientIdAsync(CancellationToken)`: `DiscordSocketClient.GetApplicationInfoAsync()`, which keeps a successful result itself (verified). It passes the token and uses the same `RetryMode`.

### 3. Access (new folder `Infrastructure/Access`)

**`AccessOptions`** – not bound to the configuration, so it adds no setting; only tests change it.

| Property | Default | Meaning |
|---|---|---|
| `CacheDuration` | 1 min | a result is reused without asking Discord |
| `MaximumAge` | 3 min | a positive result is reused when Discord cannot be asked |
| `CheckInterval` | 1 min | check of open connections |
| `RequestTimeout` | 10 s | longest duration of one check at Discord (both requests together) and of reading the client ID |

**`AdministratorService`** (singleton) – `Task<bool> IsAdministratorAsync(ulong userId, CancellationToken)`:

- Keeps one entry per user in `IMemoryCache`, created under a lock, with a sliding expiration of `MaximumAge`. An entry that was not used for that long holds no usable result, so removing it loses nothing, and the cache does not grow with every Discord user who ever signed in. The age of a result counts from the moment before the request to Discord; use the injected `TimeProvider`.
- Simultaneous calls for one user share one request, like `DatabaseHealthCheck`. Any Discord user can sign in and must not be able to exhaust the rate limit of the bot. A cancelled caller only stops waiting.
- The shared request has its own `CancellationTokenSource(RequestTimeout)`. When Discord does not answer, it ends as a failure after that time, and everyone waiting for it gets a decision.
- On a failure, including the timeout: log a warning with the user ID and the exception message; return true only when the last successful result is positive and younger than `MaximumAge` at that moment, otherwise false. It never throws.
- Longest time after a loss, as an upper bound: `CacheDuration` + `CheckInterval` + 2 × `RequestTimeout` = 2 min 20 s normally, `MaximumAge` + `CheckInterval` + 2 × `RequestTimeout` = 4 min 20 s while Discord fails or does not answer.

**Authorization** – `AdministratorRequirement` and `AdministratorAuthorizationHandler` (reads the user ID from `ClaimTypes.NameIdentifier`, asks `AdministratorService`). `DefaultPolicy` and `FallbackPolicy` are the same policy: authenticated and administrator.

- **Decision:** the cookie only proves who the user is; the permission is evaluated on every request. A non-administrator therefore gets a cookie and is sent to `/access-denied` by the cookie handler. Alternatives such as checking once in the callback or in `OnValidatePrincipal` need a second mechanism for the later checks.

**Authentication** – `AddPenguAccess` registers the cookie scheme as default (`LoginPath` `/sign-in`, `AccessDeniedPath` `/access-denied`, `ReturnUrlParameter` `returnUrl`) and the scheme `Discord` through the built-in `AddOAuth<OAuthOptions, DiscordAuthenticationHandler>`; no new package.

- Options: scope `identify`, PKCE, `CallbackPath` `/sign-in/callback`, `prompt=consent`, tokens not saved, correlation cookie `SameSite=Lax` and `SecurePolicy=SameAsRequest` (local development uses HTTP). Endpoints: `https://discord.com/oauth2/authorize`, `https://discord.com/api/oauth2/token`, `https://discord.com/api/users/@me`. Claims: `id` as `NameIdentifier`, `username` as `Name`. The client secret comes from `IOptions<DiscordOptions>`.
- **Why `prompt=consent`:** with `none`, Discord redirects a user who already agreed straight back, so after signing out one click signs the same account in again, and somebody with the wrong account cannot change it in Pengu. With `consent`, Discord shows its confirmation at every sign-in. The cost is one more click, at most every 14 days without use.
- `DiscordAuthenticationHandler : OAuthHandler<OAuthOptions>` overrides:
  - `HandleChallengeAsync` and `HandleRemoteAuthenticateAsync`: set `Options.ClientId` from `DiscordApplicationProvider`, limited by `RequestTimeout`, before calling the base. `OAuthOptions` requires a non-empty ID as soon as it is created, which happens on the first request of any kind, so it starts with a placeholder. Both overrides are needed, because the callback can arrive after a restart.
  - `CreateTicketAsync`: reads the user with the access token and runs the claim actions.
- **Duration (Q2):** the challenge sets `IsPersistent = true`, so the cookie survives closing the browser. Cookie options: `ExpireTimeSpan` 14 days, `SlidingExpiration`, and `OnCheckSlidingExpiration` with `ShouldRenew` when more than one hour has elapsed. **Why the event:** by default the cookie is renewed only after half of its lifetime, so a sign-in could end about seven days after its last use. With the event it lasts 14 days after the last use, less at most one hour. Verified, including that the cookie handler takes the `TimeProvider` from the services.
- Failures: when the client ID cannot be read, also because Discord does not answer in time, the challenge logs a warning and redirects to `/sign-in?failed=true`. `OnRemoteFailure` does the same and logs only the message. Cancelling at Discord leads to `/sign-in` (`AccessDeniedPath` of the OAuth options).

**`AccessMonitoringMiddleware`** – for an authenticated request to an endpoint without `IAllowAnonymous`: while the request runs, ask `AdministratorService` every `CheckInterval`; on false call `HttpContext.Abort()`. When the request ends, stop and await the check.

- **Why:** an interactive page lives on one long WebSocket request to `/_blazor`, which is authorized only when it is opened. Aborting it works on the server regardless of what the browser does. A `RevalidatingServerAuthenticationStateProvider` alone only informs components that listen to it. Reconnecting is authorized again and rejected.
- Verified: a WebSocket request to `/_blazor` and a `GET` of `/_blazor/negotiate` get 401 when anonymous and 403 without the permission. `POST /_blazor/negotiate` gets 400 in both cases, because the status code pages execute the 401 or 403 again as a `POST` to `/not-found`, which fails the antiforgery check. No connection is negotiated; an administrator gets 200. This stays as it is.
- Verified on Kestrel with a WebSocket to `/_blazor`: closed within 200 ms at a 300 ms interval.

**`AccessEndpoints.MapPenguAccess`** – both `AllowAnonymous`:

- `GET /sign-in/discord?returnUrl=`: challenges the scheme `Discord`. `returnUrl` is used only when `RedirectHttpResult.IsLocalUrl` accepts it, otherwise `/`.
- `POST /sign-out`: anonymous users are redirected to `/sign-in`. For signed-in users it checks `IAntiforgery.IsRequestValidAsync` explicitly, because .NET 11 does not reject a cross-site POST to an endpoint without form binding (verified). Invalid: redirect to `/` without signing out. Valid: sign out and redirect to `/sign-in`, the start screen.

### 4. Pipeline (`Program.cs`)

Order: `UseForwardedHeaders`, exception handler, status code pages, `UseAuthentication`, `UseAuthorization`, `AccessMonitoringMiddleware`, `UseAntiforgery`, endpoints.

- The authentication calls must be explicit. Otherwise ASP.NET Core adds them in front of `UseForwardedHeaders`, and the redirect URL is built with `http` and the internal host.
- `UseAntiforgery` is needed: without it `<AntiforgeryToken />` renders nothing (verified).
- `MapStaticAssets().AllowAnonymous()`; health is already anonymous. Everything else, including `/_blazor` and unknown paths, falls under the fallback policy (verified).

### 5. Pages (`Components`)

- **Start screen (Q1):** new `Pages/SignIn.razor` at `/sign-in` with the logo and the heading "Pengu"; with `failed=true` also "The sign-in failed. Please try again.". It has no sign-in button of its own.
  - **Decision: the start screen is the sign-in page, and `/` stays protected.** An anonymous request to `/` is redirected to it, so the visitor sees exactly the requested screen. A public `/` would show different content to visitors and administrators, would add a public address the concept does not list, and would have to hide the state of the bot by itself.
  - Any other protected address, including an unknown one, leads to the same screen with `returnUrl`; after the sign-in the user continues there.
  - Signing out, cancelling at Discord and failed sign-ins end on this screen as well.
- **Logo:** the existing penguin `wwwroot/favicon.svg`, referenced with `@Assets["favicon.svg"]`. It is the only picture in the repository.
- **Navigation bar:** `MainLayout` gets a `<nav>` in the header with the existing link "Pengu" on the left and the new `Layout/AccountNavigation.razor` on the right. It must also fit on a phone. The component reads the cascading `Task<AuthenticationState>` and shows:
  - anonymous: the link "Sign in with Discord", styled as a button, to `/sign-in/discord` with the escaped `returnUrl` and `data-enhance-nav="false"`;
  - signed in, administrator or not: the user name and the button "Sign out", a POST form to `/sign-out` with `<AntiforgeryToken />`.
  - It does not use `<AuthorizeView>`, whose default policy requires an administrator: a signed-in user on the access denied page would then see "Sign in" and could not sign out.
  - `returnUrl` comes from `[SupplyParameterFromQuery]`, which also works in this component although it is not a page (verified). Without it, as on the error page, the sign-in leads to `/`.
  - Register `AddCascadingAuthenticationState`.
- New `Pages/AccessDenied.razor`: "You need the Administrator permission on the Discord server. A change of your permissions can take a few minutes to apply. If you used the wrong Discord account, sign out and sign in with another one." and a link to the start page to try again. The sign-out is in the navigation bar.
- `[AllowAnonymous]` on `SignIn`, `AccessDenied`, `Error` and `NotFound`. `NotFound` counts as one of the "error pages" of the concept and contains no data. If it were protected, the status code pages would turn the 401 of `/_blazor` into a redirect to the sign-in (verified). An anonymous request to an unknown path still leads to the sign-in.
- `Routes.razor` stays: the router is rendered statically, so every page is authorized as an endpoint.
- Logic goes into code-behind files. Styles for the navigation bar, the button and the logo go into `app.css`.

## Discord surface

- `/ping` is registered for the configured server instead of globally; global commands are deleted on startup.
- Interactions of other servers and direct messages are ignored.
- OAuth2: scope `identify`, `prompt=consent`, redirect URL `<address>/sign-in/callback`.
- Gateway intents and bot permissions: unchanged (`Guilds`, none).

## Data and configuration

- No change of the model, no migration.
- Environment variables, all from concept 4.1: `Discord__Token` becomes required; `Discord__ServerId` and `Discord__ClientSecret` are new and required. An existing installation has to set them before the update.

## Concept and documentation

- `docs/concept.md` 5: the not found page is one of the error pages; when Discord cannot be asked, the last result counts for a few minutes and access is denied afterwards; the start screen with the logo belongs to the sign-in and is all that an anonymous visitor sees; a sign-in ends after 14 days without use.
- `docs/concept.md` 7: a row for the start screen (logo; public) and a sentence that the navigation bar holds the sign-in button, or the user name and the sign-out button.
- The list of public addresses in concept 5 needs no new entry apart from the not found page.
- `docs/architecture.md`: folder `Infrastructure/Access`, validation of the required settings, bot section (no missing token, commands of the server), new section on access (start screen, cookie and its duration, policy, checks and their times, monitoring of connections), public endpoints.
- `docs/discord.md`: copy the server ID (Developer Mode); copy the client secret; add the redirect URLs `https://pengu.example.com/sign-in/callback` and `http://localhost:5090/sign-in/callback`; invite the bot before the first start; all three settings for local development and the container; row for the sign-in in the table of intents and permissions (none).
- `docs/operations.md`: settings table (all required), Compose example with the two new variables, `.env` note, the proxy has to forward `X-Forwarded-Proto` and `X-Forwarded-Host` because the redirect URL is built from them, remove "The web interface has no sign-in yet", behavior when Discord is not reachable (no sign-in; access ends after a few minutes).
- `README.md`: state of the project, `dotnet user-secrets` for the new settings, remove "Without a token the application starts as well".

## Tests

All in `tests/Pengu.Tests`; none needs Docker unless stated. No new package.

**Infrastructure**

- `PenguApplicationFactory`: set valid placeholder values for the Discord settings; remove the hosted `BotService` unless a test asks for it; always replace the gateway, so that no test connects to Discord; replace `DiscordSocketConfig` with one whose `RestClientProvider` and `WebSocketProvider` return the stubs below; replace `Backchannel` of the `Discord` OAuth options; allow changes of `AccessOptions`. Add a helper that logs the Discord client in and performs the sign-in for a user ID, with `AllowAutoRedirect = false`, and returns the client with its cookies.
- New `DiscordRestClientStub : IRestClient`: records requests; answers `gateway/bot`, `users/@me`, `oauth2/applications/@me`, `guilds/{id}`, `guilds/{id}/members/{id}`, the command endpoints and `interactions/{id}/{token}/callback`. Roles can be changed. It can fail with a given status, and it can accept a request and never answer it, which ends only through the token of the request, like the real client. The server JSON needs `preferred_locale` and role `color`/`colors` besides the obvious fields.
- New `DiscordGatewayStub : IWebSocketClient`, verified with the real client; text frames are sufficient. After connecting it sends op 10 (hello), answers op 2 (identify) with `READY` and an empty list of servers, and op 1 (heartbeat) with op 11. The client is ready after about 0.3 s. It can send `INTERACTION_CREATE`: the ID has to be a current snowflake, and the optional `channel` object is left out, because Discord.Net rejects an incomplete one.
- New `DiscordOAuthStub : HttpMessageHandler` for the token and user endpoints.
- `PenguEntryPoint.RunAsync`: takes all settings, with valid defaults for the Discord ones.

**New tests**

| Class | Asserts |
|---|---|
| `Hosting/RequiredSettingsTests` | All four settings empty or whitespace: an `OptionsValidationException` with exactly one message naming all four; a single missing one: only that name |
| `Infrastructure/Bot/DiscordOptionsTests` | Malformed server ID or token stops the application and names the variable; the token appears nowhere in `exception.ToString()`, including `"abc…` |
| `Infrastructure/Bot/BotServiceTests` | Runs the real `BotService` with both stubs. `CommandsAreRegisteredForConfiguredServer`: `ping` is sent to `applications/{id}/guilds/{server}/commands`, an empty list to `applications/{id}/commands`. `OnlyConfiguredServerIsServed`: `/ping` arrives from another server, as a direct message, then from the configured server; after the answer to the last one, it is the only `callback` request |
| `Infrastructure/Bot/ServerAdministratorSourceTests` | Owner without roles, *Administrator* role and `@everyone` with *Administrator*: true; *Manage Server*, no role, non-member, unknown server: false. `BadGatewayIsNotRepeated`: a 502 throws after exactly one request |
| `Infrastructure/Access/AdministratorServiceTests` | Manual `TimeProvider`: reuse within `CacheDuration`; new request afterwards; lost permission is noticed; failure within `MaximumAge` keeps a positive result, later denies; failure without a result denies; simultaneous calls send one request |
| (same class) | `UnansweredRequestEndsWithinLimit`: `RequestTimeout` is shortened to a few hundred milliseconds (it runs on the real clock, not on the `TimeProvider`) and the stub never answers. The call returns within a guard of a few seconds: false without a previous result and with a positive one older than `MaximumAge`, true with a younger one; two simultaneous callers both get the answer, and the next call sends a new request. `UnusedEntriesAreRemoved`: with a `MemoryCache` whose clock the test moves, no entry is left after `MaximumAge` without use (verified with `Compact(0)` and `Count`) |
| `Infrastructure/Access/AccessOptionsTests` | With the defaults, both upper bounds of section 3 are below five minutes |
| `Infrastructure/Access/SignInTests` | Criterion 1 for all four kinds of user; the challenge carries client ID, scope `identify`, `prompt=consent` and the redirect URL, also with `X-Forwarded-Proto`/`-Host`; `returnUrl` is followed when local and replaced by `/` for `//example.com`; cancelling and a failed token exchange lead to the start screen without a sign-in cookie, the latter with the message; an unavailable client ID leads to `failed=true`, both when Discord fails and, with a shortened `RequestTimeout`, when it never answers; `LostPermissionEndsAccess` on the next request |
| (same class) | `AnonymousVisitorSeesStartScreen`: `/` leads to `/sign-in`, which shows the logo and "Sign in with Discord" in the navigation bar and not the state of the bot; the button keeps the `returnUrl` of another address. `SignInLastsFourteenDays` with a manual `TimeProvider` that starts at the current time: the cookie has an expiry 14 days ahead; after two hours a request renews it; it is valid 13 days after the last use and leads to the sign-in after more than 14 days |
| `Components/AccountNavigationTests` | bUnit: anonymous shows only the sign-in button, with and without `returnUrl`; signed in, also without the permission, shows the user name and "Sign out" and no sign-in button. `<AntiforgeryToken />` needs an `AntiforgeryStateProvider` in the services of the test |
| `Infrastructure/Access/SignOutTests` | With a token the answer leads to the start screen and the next request to the sign-in; without a token the user stays signed in |
| `Infrastructure/Access/AccessMonitoringTests` | An open WebSocket to `/_blazor` is closed after the permission is lost and stays open while it exists; an anonymous connection gets 401, one without the permission 403. `UnansweredRequestsEndConnection`: with shortened `AccessOptions`, the stub stops answering while the connection is open, and the connection is closed once `MaximumAge` has passed. Must run on Kestrel (`UseKestrel(0)`, `StartServer()`): the test server does not pass the abort on to its WebSocket client (verified) |
| `Hosting/EndpointAccessTests` | Enumerates all endpoints of `EndpointDataSource`. The anonymous ones that are not static assets equal the explicit list `/sign-in`, `/sign-in/discord`, `/sign-out`, `/access-denied`, `/error`, `/not-found`, `/health`. Every other endpoint, called anonymously with each method of its metadata, or with `GET` when it has none (the endpoints of `/_blazor`), and an unknown path answer with 401 or a redirect to `/sign-in`; no other status is accepted (verified for every endpoint and method that exists today, in Production and Development). A separate test `NegotiationIsRejected` covers `POST /_blazor/negotiate`: 400 when anonymous, 200 for an administrator, so that the 400 is not accepted for a request that is malformed anyway. Asserts that the enumeration contains `/` and `/_blazor`, so that it cannot pass empty |
| `Hosting/SecretsTests` | Runs with the real `BotService` and both stubs. Collects all logs from level Trace, with `LogLevel` of `DiscordSocketConfig` at `Debug`, during the start of the bot until it is ready, a sign-in, a failed token exchange and a failed request to Discord, and the content of all pages; neither token nor client secret occurs |

**Changed tests**

- `HomeTests`, `BotStatusProviderTests`: "Disconnected" instead of the missing token.
- `ApplicationTests`: start page and not found page as a signed-in administrator.
- `DatabaseOptionsTests`: the missing connection string moves to `RequiredSettingsTests`; malformed ones stay.
- `ContainerImageFixture` (integration): placeholder Discord settings. The container then gets 401 from Discord and keeps running (verified: `LoginAsync` sends no request, the gateway connection retries). `ContainerImageTests.ContainerServesWebInterfaceOnHttpPort` (integration): `/` leads to the start screen with "Sign in with Discord".

## Out of scope

- The pages of concept 7 and the settings of concept 4.2; there is no interactive page yet, so criterion 2 is proven on the connection that every interactive page uses.
- Ending open connections in other tabs on sign-out; the criteria only cover the loss of the permission.

## Open questions

_None._

## Notes

- #5 is closed and its result (Data Protection keys in the database) is on the branch, so sign-ins survive a new container.
- While Discord is not reachable, nobody can sign in, and signed-in administrators lose access after about three to four and a half minutes. This follows from the five-minute rule of the concept.
- On an open interactive page, the user sees the reconnect message of Blazor when the connection is ended; reloading shows the access denied page. The page does not navigate on its own.
- Depending on the environment, ASP.NET Core adds endpoints such as `{**path:file}` and `/_framework/dotnet-browser-tools/...`; they fall under the fallback policy and appear in `EndpointAccessTests`, which has to replace route parameters with a value.
- A sign-in has no fixed maximum: whoever uses the web interface at least every 14 days stays signed in. The permission is still checked continuously, and on a shared computer the user has to sign out.
- An open interactive page alone does not count as use, because only requests renew the cookie. The open connection is not ended by the 14 days, only by a lost permission.
- The Discord documentation describes `prompt=consent` as asking again for the approval. That its screen also names the account and offers to change it could not be tried here. The maintainer should check the first sign-in and the change of account against Discord before the release; the pull request should say so.
- The logo is the existing favicon; the lead names it in the pull request, so that the maintainer can supply another file.
- The prompt carried no intended solution. It passed on the maintainer's two chat answers as background; `00-lead.md` records the same.

## Revision

Revision 1, on the findings of `03-plan-reviewer.md`:

| Finding | Addressed by |
|---|---|
| 1 (blocking): no test for the limit of the requests | Section 3: the limit is `AccessOptions.RequestTimeout`, owned by the shared request of `AdministratorService`, so tests can shorten it. Tests: `AdministratorServiceTests.UnansweredRequestEndsWithinLimit`, `AccessMonitoringTests.UnansweredRequestsEndConnection`, and the client ID that is never answered in `SignInTests`. Each fails when the limit is left out. The upper bounds are corrected to two limits, 4 min 20 s |
| 2: retry mode | Section 2: `RetryMode.RetryRatelimit` for all three requests, with the measured reason; `ServerAdministratorSourceTests.BadGatewayIsNotRepeated` |
| 3: answers of the negotiation | Section 3: statement corrected and measured, also without the permission. `EndpointAccessTests` uses `GET` for endpoints without method metadata and accepts no 400; `NegotiationIsRejected` covers the `POST` on its own |
| 4: wiring of `BotService` unproven | `BotServiceTests` runs the real service with `DiscordGatewayStub`. `SlashCommandRegistration`, `DiscordOptions.IsConfiguredServer` and their tests existed only for testability and are dropped |
| 5: start of the bot missing in `SecretsTests` | The test runs the real `BotService` with the replaced gateway |
| 6: `prompt=none` | Section 3: `prompt=consent`, whose behavior is documented; the access denied page names the change of account; the check against Discord is in the notes |
| 7: cache without expiration | Section 3: sliding expiration of `MaximumAge`; `AdministratorServiceTests.UnusedEntriesAreRemoved` |
| 8: logo | Decided by the lead: named in the pull request |

The maintainer's answers (Q1 start screen with the logo and the sign-in button in the navigation bar, Q2 14 days without use) are unchanged in sections 3 and 5.

## Follow-up candidates

_None._
