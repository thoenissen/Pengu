Role: planner
Commit: 67c4f7d6d54d37a4f0d45e0e7861aec77f19d2a4
Verdict: plan ready

One issue: #6. This handover replaces `01-planner.md` completely and contains the maintainer's answers from `00-lead.md`.

"Verified" marks what was tried in a throwaway copy of the repository outside the working tree (.NET 11.0.1, Discord.Net 3.20.2) or read in the decompiled Discord.Net 3.20.2.

## Goal

A visitor who is not signed in sees a start screen with the logo and a sign-in button in the navigation bar. Everything else requires a sign-in with Discord and the *Administrator* permission on the configured server; its owner has it implicitly. Signed-in users without it see the access denied page. A sign-in lasts until it was not used for 14 days, also after closing the browser. Somebody who loses the permission loses access within five minutes, also on a page that is already open. The bot offers its commands on the configured server only. An installation without all four required settings stops on startup and names the missing ones.

## Acceptance criteria

| # | Criterion | Met by | Test |
|---|---|---|---|
| 1 | Administrator and owner can sign in; a member with only *Manage Server* and a non-member see the access denied page | `ServerAdministratorSource`, `AdministratorAuthorizationHandler`, `DiscordAuthenticationHandler`, `/access-denied` | `SignInTests.AdministratorsReachStartPage`, `SignInTests.OtherUsersSeeAccessDeniedPage` (whole flow, real Discord.Net client and OAuth handler, only HTTP is replaced) |
| 2 | Access ends within five minutes, including an open interactive page | `AdministratorService` (limited reuse of a result), authorization on every request, `AccessMonitoringMiddleware` (ends open connections) | `AdministratorServiceTests`, `SignInTests.LostPermissionEndsAccess`, `AccessMonitoringTests`, `AccessOptionsTests` |
| 3 | Anonymous requests to anything not public lead to the sign-in or are rejected; a test covers all endpoints | Fallback policy plus `AllowAnonymous` at each public endpoint | `EndpointAccessTests` |
| 4 | Stops on startup with one message that names all missing settings | `RequiredSettingsValidator` | `RequiredSettingsTests` |
| 5 | Neither token nor client secret in logs or pages | Validation of the token without quoting it, no logging of options | `SecretsTests`, `DiscordOptionsTests` |

Maintainer answers: start screen and navigation bar by `AccountNavigationTests` and `SignInTests.AnonymousVisitorSeesStartScreen`; 14 days by `SignInTests.SignInLastsFourteenDays`.

Scope items without a criterion: "slash commands for the configured server only" by `SlashCommandRegistrationTests`, "other servers are ignored" by `DiscordOptionsTests.OnlyConfiguredServerIsServed`.

## Approach

### 1. Required settings (`Infrastructure/Hosting`, `Infrastructure/Bot`, `Infrastructure/Database`)

- New `RequiredSettings` (empty options class) and `RequiredSettingsValidator : IValidateOptions<RequiredSettings>`, registered with `ValidateOnStart` by `AddPenguRequiredSettings`. The validator reads `IConfiguration` for the four keys of concept 4.1; empty and whitespace count as missing. Message: `The following required environment variables are not set: ConnectionStrings__Database, Discord__Token.`
- **Why one validator:** separate options validations are thrown as an `AggregateException`, not as one message. Therefore remove the "is not set" validation from `AddPenguDatabase`; its "does not contain a valid connection string" validation stays and already ignores an empty value.
- `DiscordOptions`: `Token` (string?), `ClientSecret` (string?), `ServerId` (ulong). Fill it with `.Configure<IConfiguration>` and `ulong.TryParse`, as `DatabaseOptions` does, not with `BindConfiguration`: binding an empty or malformed value to `ulong` throws before the validation can name the setting.
- Validations of `DiscordOptions`, with `ValidateOnStart`; both ignore an empty value, which the required settings report, and neither quotes the value:
  - `Discord__ServerId` is a positive number.
  - `Discord__Token` contains only `A-Z a-z 0-9 . _ -`. **This is needed for criterion 5.** Verified: with a stray quotation mark, `LoginAsync` throws `FormatException: The format of value 'Bot "<token>' is invalid.`, and the host logs it when `BotService` fails.
- `DiscordOptions.IsConfiguredServer(ulong? serverId)` is the check for foreign servers.

### 2. Bot (`Infrastructure/Bot`)

- `BotService`: remove the branch for a missing token. `OnInteractionCreatedAsync` returns without an answer when `IsConfiguredServer(interaction.GuildId)` is false; this includes direct messages. There are no other event handlers for servers today.
- New `SlashCommandRegistration` with `RegisterAsync(InteractionService interactions, DiscordRestClient client)`: `RegisterCommandsToGuildAsync(ServerId)`, then `client.BulkOverwriteGlobalCommands([])`. The second call removes the global `/ping` of earlier versions, which would otherwise stay on every server and appear twice on the configured one. `BotService.OnReadyAsync` calls it with `_client.Rest` and keeps its error handling. It takes the REST client so that it is testable: verified with `DiscordRestClient` and a replaced `RestClientProvider`; the socket client refuses the registration without a gateway connection.
- `BotStatus.NotConfigured` is removed; `BotStatusProvider` no longer needs the options; `Home.razor.cs` drops the text.
- New `ServerAdministratorSource.IsAdministratorAsync(ulong userId, CancellationToken)`: `client.Rest.GetGuildAsync(ServerId)`, then `guild.GetUserAsync(userId)`, then `GuildPermissions.Administrator`.
  - Verified: the property covers the owner and the permissions of `@everyone`; *Manage Server* alone gives false; an unknown member gives `null`, hence false.
  - **REST instead of the gateway cache:** the cache holds other members only with the privileged intent `GuildMembers`. *Get Guild Member* needs no intent.
  - Both calls share a limit of ten seconds through `RequestOptions.CancelToken`. A server that is not found (`null`) logs a warning that the bot is not a member of the server and gives false. Other failures are thrown.
- New `DiscordApplicationProvider.GetClientIdAsync()`: `DiscordSocketClient.GetApplicationInfoAsync()`, which keeps a successful result itself (verified). It has the same ten-second limit.

### 3. Access (new folder `Infrastructure/Access`)

**`AccessOptions`** – not bound to the configuration, so it adds no setting; only tests change it.

| Property | Default | Meaning |
|---|---|---|
| `CacheDuration` | 1 min | a result is reused without asking Discord |
| `MaximumAge` | 3 min | a positive result is reused when Discord cannot be asked |
| `CheckInterval` | 1 min | check of open connections |

**`AdministratorService`** (singleton) – `Task<bool> IsAdministratorAsync(ulong userId)`:

- Keeps one entry per user in `IMemoryCache`. The age of a result counts from the moment before the request to Discord; use the injected `TimeProvider`.
- Simultaneous calls for one user share one request, like `DatabaseHealthCheck`. Any Discord user can sign in and must not be able to exhaust the rate limit of the bot. A cancelled caller only stops waiting.
- On a failure: log a warning with the user ID and the exception message; return true only when the last successful result is positive and younger than `MaximumAge`, otherwise false. It never throws.
- Longest time after a loss: 1 min + 1 min + 10 s normally, 3 min + 1 min + 10 s while Discord fails.

**Authorization** – `AdministratorRequirement` and `AdministratorAuthorizationHandler` (reads the user ID from `ClaimTypes.NameIdentifier`, asks `AdministratorService`). `DefaultPolicy` and `FallbackPolicy` are the same policy: authenticated and administrator.

- **Decision:** the cookie only proves who the user is; the permission is evaluated on every request. A non-administrator therefore gets a cookie and is sent to `/access-denied` by the cookie handler. Alternatives such as checking once in the callback or in `OnValidatePrincipal` need a second mechanism for the later checks.

**Authentication** – `AddPenguAccess` registers the cookie scheme as default (`LoginPath` `/sign-in`, `AccessDeniedPath` `/access-denied`, `ReturnUrlParameter` `returnUrl`) and the scheme `Discord` through the built-in `AddOAuth<OAuthOptions, DiscordAuthenticationHandler>`; no new package.

- Options: scope `identify`, PKCE, `CallbackPath` `/sign-in/callback`, `prompt=none` (Discord skips its consent screen for users who already agreed), tokens not saved, correlation cookie `SameSite=Lax` and `SecurePolicy=SameAsRequest` (local development uses HTTP). Endpoints: `https://discord.com/oauth2/authorize`, `https://discord.com/api/oauth2/token`, `https://discord.com/api/users/@me`. Claims: `id` as `NameIdentifier`, `username` as `Name`. The client secret comes from `IOptions<DiscordOptions>`.
- `DiscordAuthenticationHandler : OAuthHandler<OAuthOptions>` overrides:
  - `HandleChallengeAsync` and `HandleRemoteAuthenticateAsync`: set `Options.ClientId` from `DiscordApplicationProvider` before calling the base. `OAuthOptions` requires a non-empty ID as soon as it is created, which happens on the first request of any kind, so it starts with a placeholder. Both overrides are needed, because the callback can arrive after a restart.
  - `CreateTicketAsync`: reads the user with the access token and runs the claim actions.
- **Duration (Q2):** the challenge sets `IsPersistent = true`, so the cookie survives closing the browser. Cookie options: `ExpireTimeSpan` 14 days, `SlidingExpiration`, and `OnCheckSlidingExpiration` with `ShouldRenew` when more than one hour has elapsed. **Why the event:** by default the cookie is renewed only after half of its lifetime, so a sign-in could end about seven days after its last use. With the event it lasts 14 days after the last use, less at most one hour. Verified, including that the cookie handler takes the `TimeProvider` from the services.
- Failures: when the client ID cannot be read, the challenge logs a warning and redirects to `/sign-in?failed=true`. `OnRemoteFailure` does the same and logs only the message. Cancelling at Discord leads to `/sign-in` (`AccessDeniedPath` of the OAuth options).

**`AccessMonitoringMiddleware`** – for an authenticated request to an endpoint without `IAllowAnonymous`: while the request runs, ask `AdministratorService` every `CheckInterval`; on false call `HttpContext.Abort()`. When the request ends, stop and await the check.

- **Why:** an interactive page lives on one long WebSocket request to `/_blazor`, which is authorized only when it is opened. Aborting it works on the server regardless of what the browser does. A `RevalidatingServerAuthenticationStateProvider` alone only informs components that listen to it. Reconnecting is authorized again and gets 401.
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
- New `Pages/AccessDenied.razor`: "You need the Administrator permission on the Discord server. A change of your permissions can take a few minutes to apply." and a link to the start page to try again. The sign-out is in the navigation bar.
- `[AllowAnonymous]` on `SignIn`, `AccessDenied`, `Error` and `NotFound`. `NotFound` counts as one of the "error pages" of the concept and contains no data. If it were protected, the status code pages would turn the 401 of `/_blazor` into a redirect to the sign-in (verified). An anonymous request to an unknown path still leads to the sign-in.
- `Routes.razor` stays: the router is rendered statically, so every page is authorized as an endpoint.
- Logic goes into code-behind files. Styles for the navigation bar, the button and the logo go into `app.css`.

## Discord surface

- `/ping` is registered for the configured server instead of globally; global commands are deleted on startup.
- Interactions of other servers and direct messages are ignored.
- OAuth2: scope `identify`, redirect URL `<address>/sign-in/callback`.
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

- `PenguApplicationFactory`: set valid placeholder values for the Discord settings; always remove the hosted `BotService`, so that no test connects to Discord; replace `DiscordSocketConfig` with one whose `RestClientProvider` returns the stub below; replace `Backchannel` of the `Discord` OAuth options; allow changes of `AccessOptions`. Add a helper that logs the Discord client in and performs the sign-in for a user ID, with `AllowAutoRedirect = false`, and returns the client with its cookies.
- New `DiscordRestClientStub : IRestClient`: records requests; answers `users/@me`, `oauth2/applications/@me`, `guilds/{id}`, `guilds/{id}/members/{id}` and the command endpoints; roles can be changed and failures switched on. The server JSON needs `preferred_locale` and role `color`/`colors` besides the obvious fields.
- New `DiscordOAuthStub : HttpMessageHandler` for the token and user endpoints.
- `PenguEntryPoint.RunAsync`: takes all settings, with valid defaults for the Discord ones.

**New tests**

| Class | Asserts |
|---|---|
| `Hosting/RequiredSettingsTests` | All four settings empty or whitespace: an `OptionsValidationException` with exactly one message naming all four; a single missing one: only that name |
| `Infrastructure/Bot/DiscordOptionsTests` | Malformed server ID or token stops the application and names the variable; the token appears nowhere in `exception.ToString()`, including `"abc…`; `OnlyConfiguredServerIsServed` for the configured, another and no server |
| `Infrastructure/Bot/SlashCommandRegistrationTests` | `ping` is sent to `applications/{id}/guilds/{server}/commands`, an empty list to `applications/{id}/commands` |
| `Infrastructure/Bot/ServerAdministratorSourceTests` | Owner without roles, *Administrator* role and `@everyone` with *Administrator*: true; *Manage Server*, no role, non-member, unknown server: false |
| `Infrastructure/Access/AdministratorServiceTests` | Manual `TimeProvider`: reuse within `CacheDuration`; new request afterwards; lost permission is noticed; failure within `MaximumAge` keeps a positive result, later denies; failure without a result denies; simultaneous calls send one request |
| `Infrastructure/Access/AccessOptionsTests` | With the defaults, each worst case of section 3 including the request limit is below five minutes |
| `Infrastructure/Access/SignInTests` | Criterion 1 for all four kinds of user; the challenge carries client ID, scope `identify` and the redirect URL, also with `X-Forwarded-Proto`/`-Host`; `returnUrl` is followed when local and replaced by `/` for `//example.com`; cancelling and a failed token exchange lead to the start screen without a sign-in cookie, the latter with the message; an unavailable client ID leads to `failed=true`; `LostPermissionEndsAccess` on the next request |
| (same class) | `AnonymousVisitorSeesStartScreen`: `/` leads to `/sign-in`, which shows the logo and "Sign in with Discord" in the navigation bar and not the state of the bot; the button keeps the `returnUrl` of another address. `SignInLastsFourteenDays` with a manual `TimeProvider` that starts at the current time: the cookie has an expiry 14 days ahead; after two hours a request renews it; it is valid 13 days after the last use and leads to the sign-in after more than 14 days |
| `Components/AccountNavigationTests` | bUnit: anonymous shows only the sign-in button, with and without `returnUrl`; signed in, also without the permission, shows the user name and "Sign out" and no sign-in button. `<AntiforgeryToken />` needs an `AntiforgeryStateProvider` in the services of the test |
| `Infrastructure/Access/SignOutTests` | With a token the answer leads to the start screen and the next request to the sign-in; without a token the user stays signed in |
| `Infrastructure/Access/AccessMonitoringTests` | An open WebSocket to `/_blazor` is closed after the permission is lost and stays open while it exists; an anonymous connection gets 401. Must run on Kestrel (`UseKestrel(0)`, `StartServer()`): the test server does not pass the abort on to its WebSocket client (verified) |
| `Hosting/EndpointAccessTests` | Enumerates all endpoints of `EndpointDataSource`. The anonymous ones that are not static assets equal the explicit list `/sign-in`, `/sign-in/discord`, `/sign-out`, `/access-denied`, `/error`, `/not-found`, `/health`. Every other endpoint, called anonymously with its own method, and an unknown path answer with 401 or a redirect to `/sign-in`. Asserts that the enumeration contains `/` and `/_blazor`, so that it cannot pass empty |
| `Hosting/SecretsTests` | Collects all logs from level Trace during the start, a sign-in, a failed token exchange and a failed request to Discord, and the content of all pages; neither token nor client secret occurs |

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
- While Discord is not reachable, nobody can sign in, and signed-in administrators lose access after about three to four minutes. This follows from the five-minute rule of the concept.
- On an open interactive page, the user sees the reconnect message of Blazor when the connection is ended; reloading shows the access denied page. The page does not navigate on its own.
- In the Development environment ASP.NET Core adds the endpoints `{**path:file}` and `/_framework/dotnet-browser-tools/...`; they fall under the fallback policy and appear in `EndpointAccessTests`, which has to replace route parameters with a value.
- A sign-in has no fixed maximum: whoever uses the web interface at least every 14 days stays signed in. The permission is still checked continuously, and on a shared computer the user has to sign out.
- An open interactive page alone does not count as use, because only requests renew the cookie. The open connection is not ended by the 14 days, only by a lost permission.
- The prompts carried no intended solution.

## Revision

There was no plan review yet; this revision contains the maintainer's answers.

| Answer | Addressed by |
|---|---|
| Q1: start screen with the logo, sign-in button in the navigation bar | Section 5: `/sign-in` becomes the start screen, `AccountNavigation` holds the sign-in and sign-out for all pages; the separate sign-out form of the first plan is dropped. Public endpoints: unchanged, because `/` stays protected. Other addresses, signing out and failed sign-ins lead to the start screen. Concept 5 and 7 and the tests are extended |
| Q2: 14 days without use, also after closing the browser | Section 3, "Duration": persistent cookie, 14 days, renewed on use after one hour. Concept 5 and `SignInTests.SignInLastsFourteenDays` |

## Follow-up candidates

_None._
