# Architecture

This is a short overview for contributors. The [concept](concept.md) is the single source of truth for scope, architecture and domain rules, including the parts that are not implemented yet; this overview describes the current code.

## Building blocks

One process hosts the bot and the web interface, so both share services and state through dependency injection.

| Folder of `src/Pengu` | Purpose |
|---|---|
| `Features/<Feature>` | Interaction modules, pages and services of one feature |
| `Features/Twitch` | Storage of the Twitch credentials; page for the notifications, which cannot be managed yet |
| `Infrastructure/Bot` | Connection to Discord: client, command registration, execution of interactions, bot state |
| `Infrastructure/Access` | Sign-in with Discord, permission check, monitoring of open connections |
| `Infrastructure/Database` | Database context, migrations and their execution on startup, database health check |
| `Infrastructure/Health`, `Infrastructure/Hosting` | Health endpoint, required settings, logging, forwarded headers |
| `Components` | Root component, layout and general pages of the web interface |

## Startup and database

1. The configuration is validated. `RequiredSettingsValidator` stops the application with one message that names every missing setting. Malformed values stop it as well; the message names the variable but never quotes the value, because it can contain a secret.
2. `DatabaseMigrationService` applies the pending migrations. It waits while the database is not reachable, and stops the application on failures that waiting does not fix.
3. The other hosted services start: the bot and the web server. They can rely on a complete schema.

`PenguDbContext` also stores the Data Protection keys, so a new container can still decrypt what an earlier one encrypted. The keys themselves are not encrypted.

`DatabaseHealthCheck` opens its own connection outside the pool. The health endpoint is public, so simultaneous requests share one check.

### Settings

The table `Settings` holds the settings that are edited in the web interface, one row per key. `TwitchSettingsService` reads and saves the Twitch credentials:

- It reads the database on every call and caches nothing, so saved settings apply without a restart.
- The client secret is encrypted with Data Protection before it reaches the entity. The purpose contains the key of the setting, so an encrypted value cannot be moved to another one.
- The status for the page only says whether a client secret is set. Saving without one keeps the stored secret.

## Bot

`BotService` is a hosted service:

1. It discovers all interaction modules of the assembly, signs in and starts the client. Discord.Net reconnects on its own; a rejected token shows up as error `401` in the log.
2. When the client is ready for the first time, it registers the slash commands for the configured server and removes global ones.
3. Interactions of other servers and direct messages are ignored. Every other interaction runs in its own service scope. A failure is logged and answered with a general error message that only the user sees.

`BotStatusProvider` exposes the state of the connection to the web interface.

`ServerAdministratorSource` reads the roles of a member from the REST API, because the gateway only provides members with a privileged intent.

## Access

Everything requires an administrator of the configured server unless its endpoint allows anonymous access: the authorization policy is both the default and the fallback policy. Public are the start screen (`/sign-in`), `/sign-in/discord`, `/sign-out`, the access denied, error and not found pages, static files and `/health`. `EndpointAccessTests` lists them and fails when another one is added.

- **Sign-in**: an anonymous request is redirected to the start screen, which shows the logo; the navigation bar holds the button. `DiscordAuthenticationHandler` runs the OAuth2 flow and reads the client ID with the bot token.
- **Cookie**: it only proves who the user is. It is persistent and ends after 14 days without use; it is renewed when it is older than one hour.
- **Permission**: `AdministratorAuthorizationHandler` asks `AdministratorService` on every request. A result is reused for one minute and simultaneous checks of a user share one request. A request to Discord takes at most ten seconds; when it fails, a positive result stays valid until it is three minutes old, and Discord is not asked again for five seconds.
- **Client ID**: `ClientIdService` reads it from Discord once. Simultaneous sign-ins share the request, and a failure is reused for five seconds, because the addresses of the sign-in are public.
- **Open connections**: an interactive page uses one long WebSocket request. `AccessMonitoringMiddleware` checks the permission every minute while a request runs and aborts it when the permission is lost.

The times are in `AccessOptions`. Together they keep the limit of five minutes, which `AccessOptionsTests` checks.

## Web interface

The pages are Razor components rendered on the server. Server interactivity is registered and enabled per component.

- **Navigation**: `MainLayout` shows the links only to administrators. This is not the permission check; every page is protected by its endpoint.
- **Settings page**: a static form without server interactivity. The field of the client secret is a plain `input` instead of `InputText`, because `InputText` writes the entered value back into the page.
- **Width**: all pages fit a screen that is 360 pixels wide. `PageWidthTests` measures them in a browser that runs as a container.
