# Discord application

This guide describes how to create the Discord application that Pengu uses. Use a separate application, with its own token, for development.

## Create the bot

1. Open the [Discord Developer Portal](https://discord.com/developers/applications) and create an application with **New Application**.
2. Open **Bot** and create the token with **Reset Token**. Discord shows it only once. Whoever has the token controls the bot: never commit it, and reset it when it leaks.
3. Leave all **Privileged Gateway Intents** disabled. Pengu does not need them.

## Set up the sign-in

Administrators of the server sign in to the web interface with Discord. Open **OAuth2**:

1. Create the client secret with **Reset Secret** and copy it. Treat it like the token. Pengu reads the client ID itself.
2. Add the address of the web interface followed by `/sign-in/callback` under **Redirects**, for example `https://pengu.example.com/sign-in/callback`. For local development, add `http://localhost:5090/sign-in/callback`.

## Copy the server ID

Pengu serves exactly one server. Enable **Developer Mode** in the advanced settings of the Discord client, open the context menu of the server and select **Copy Server ID**.

## Invite the bot

Open **OAuth2**, select the scopes `bot` and `applications.commands` in the URL generator, select these bot permissions, and open the generated URL:

- *View Channels*
- *Send Messages*
- *Mention Everyone*, which is only needed when a notification mentions `@everyone` or a role that not everybody can mention

The URL contains the value `134144` for all three permissions.

Invite the bot before the first start. Otherwise it cannot register its commands, and nobody can sign in.

When the bot is already on the server, grant the permissions to its role in the server settings, or open the generated URL again and select the same server. A channel can still deny them; the *Twitch* page names what is missing.

## Configure Pengu

The token, the server ID and the client secret are required.

Local development:

```shell
dotnet user-secrets set "Discord:Token" "<token>" --project src/Pengu
dotnet user-secrets set "Discord:ServerId" "<server ID>" --project src/Pengu
dotnet user-secrets set "Discord:ClientSecret" "<client secret>" --project src/Pengu
```

Container: environment variables `Discord__Token`, `Discord__ServerId` and `Discord__ClientSecret`, see [operations.md](operations.md).

After the start, `/ping` answers on the server. The owner and members with the *Administrator* permission can sign in to the web interface, which shows the bot as connected. If the command does not appear, reload the Discord client.

## Required intents and permissions

| Feature | Gateway intents | Bot permissions |
|---|---|---|
| General (`/ping`) | `Guilds` | none |
| Twitch notifications (selection of channels and roles in the web interface, announcements and their updates, test messages) | `Guilds` | *View Channels*, *Send Messages*; *Mention Everyone* for `@everyone` and for roles that not everybody can mention |
| Sign-in to the web interface (OAuth2 scope `identify`) | none | none |
