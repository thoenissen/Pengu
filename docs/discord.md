# Discord application

This guide describes how to create the Discord application that Pengu uses. Use a separate application, with its own token, for development.

## Create the bot

1. Open the [Discord Developer Portal](https://discord.com/developers/applications) and create an application with **New Application**.
2. Open **Bot** and create the token with **Reset Token**. Discord shows it only once. Whoever has the token controls the bot: never commit it, and reset it when it leaks.
3. Leave all **Privileged Gateway Intents** disabled. Pengu does not need them.

## Invite the bot

Open **OAuth2**, select the scopes `bot` and `applications.commands` in the URL generator, and open the generated URL. No bot permissions are required at the moment.

## Configure the token

- Local development: `dotnet user-secrets set "Discord:Token" "<token>" --project src/Pengu`
- Container: environment variable `Discord__Token`, see [operations.md](operations.md)

After the start, the web interface shows the bot as connected and `/ping` answers. New commands can take a moment to appear; reload the Discord client if they do not.

## Required intents and permissions

| Feature | Gateway intents | Bot permissions |
|---|---|---|
| General (`/ping`) | `Guilds` | none |
