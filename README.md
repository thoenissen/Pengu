# Pengu

Pengu is a self-hosted multi-purpose Discord bot with a web interface.

> [!NOTE]
> Pengu is in early development. So far it contains a bot with a `/ping` command and a web interface with a sign-in for the administrators of the Discord server, which shows the state of the bot and of the connection to Twitch and has a settings page for the Twitch credentials. Twitch notifications can be managed: when a stream starts, Pengu announces it in a Discord channel and keeps the message up to date until the stream ends.

## Technology

- .NET 11, ASP.NET Core
- Blazor Web App with server interactivity
- PostgreSQL with Entity Framework Core
- [Discord.Net](https://github.com/discord-net/Discord.Net) with slash commands
- Docker image published to GitHub Container Registry

The bot and the web interface run in one application.

## Documentation

- [Project concept](docs/concept.md): scope, architecture and domain rules
- [Discord application](docs/discord.md): create the bot, token, sign-in, invitation
- [Twitch application](docs/twitch.md): create the application, client ID, client secret, notifications, state of the connection
- [Operations](docs/operations.md): container, configuration, database, backup, health and updates

## Development

The application needs a PostgreSQL database, for example a local container:

```shell
docker run --name pengu-database -d -p 127.0.0.1:5432:5432 -e POSTGRES_DB=pengu -e POSTGRES_USER=pengu -e POSTGRES_PASSWORD=pengu postgres:18
dotnet user-secrets set "ConnectionStrings:Database" "Host=localhost;Database=pengu;Username=pengu;Password=pengu" --project src/Pengu
dotnet user-secrets set "Discord:Token" "<token>" --project src/Pengu
dotnet user-secrets set "Discord:ServerId" "<server ID>" --project src/Pengu
dotnet user-secrets set "Discord:ClientSecret" "<client secret>" --project src/Pengu
dotnet run --project src/Pengu
```

The web interface is available at `http://localhost:5090`. All settings are required; the schema of the database is created on startup. [Discord application](docs/discord.md) describes where the values for Discord come from.

## Contributing

Development conventions for contributors and coding agents are described in [AGENTS.md](AGENTS.md).

## License

Pengu is licensed under the [MIT License](LICENSE).
