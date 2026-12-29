# Architecture

This is a short overview for contributors. The [concept](concept.md) is the single source of truth for scope, architecture and domain rules, including the parts that are not implemented yet; this overview describes the current code.

## Building blocks

One process hosts the bot and the web interface, so both share services and state through dependency injection.

| Folder of `src/Pengu` | Purpose |
|---|---|
| `Features/<Feature>` | Interaction modules, pages and services of one feature |
| `Infrastructure/Bot` | Connection to Discord: client, command registration, execution of interactions, bot state |
| `Infrastructure/Database` | Database context, migrations and their execution on startup, database health check |
| `Infrastructure/Health`, `Infrastructure/Hosting` | Health endpoint, logging, forwarded headers |
| `Components` | Root component, layout and general pages of the web interface |

## Startup and database

1. The configuration is validated. Without a valid connection string the application stops; the message never quotes it, because it contains the password.
2. `DatabaseMigrationService` applies the pending migrations. It waits while the database is not reachable, and stops the application on failures that waiting does not fix.
3. The other hosted services start: the bot and the web server. They can rely on a complete schema.

`PenguDbContext` also stores the Data Protection keys, so a new container can still decrypt what an earlier one encrypted. The keys themselves are not encrypted.

`DatabaseHealthCheck` opens its own connection outside the pool. The health endpoint is public, so simultaneous requests share one check.

## Bot

`BotService` is a hosted service:

1. Without `Discord:Token` it logs a warning and ends; the web interface keeps running.
2. It discovers all interaction modules of the assembly, signs in and starts the client. Discord.Net reconnects on its own; a rejected token shows up as error `401` in the log.
3. When the client is ready for the first time, it registers the slash commands globally.
4. Every interaction runs in its own service scope. A failure is logged and answered with a general error message that only the user sees.

`BotStatusProvider` exposes the state of the connection to the web interface.

## Web interface

The pages are Razor components rendered on the server. Server interactivity is registered and enabled per component.
